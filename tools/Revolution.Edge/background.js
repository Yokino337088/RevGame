import { actOnElement, callPage, cancelPage, capturePage, domSnapshot, pageBackground, pageIdentity, pageViewport } from "./page.js";
import { runInput } from "./input.js";
import { isTabAction, originPattern, runTabAction, webUrl } from "./tabs.js";
import { isRevGameEntry, revGameStartSource } from "./revgame-page.js";

// 配对的浏览器会话和当前文档分别持有。换页只会撤销文档绑定。
const stateKey = "edgeConnection";
// 持久层只记录设备身份、站点许可和上次明确选择的网址。文档 ID 和在途输入始终属于当前会话。
const profileKey = "edgeDevice";
// MV3 worker 休眠后用浏览器闹钟恢复已授权的取件循环。
const wakeAlarm = "rev-edge";
// 串行保存浏览器操作、面板绑定和标签页事件，避免旧事件覆盖新记录。
let changes = Promise.resolve();
// 单个 worker 每次只取一个会话的工单。
let pump = null;
// 浏览器会话内的在途工单和取消控制器。
const running = new Map();
// 进程或 worker 刚恢复时，先等已认证端点回执再显示在线。
let onlineKey = null;

/** 服务进程和 Edge 可以分别重启。恢复持久认证时重新建立空的标签管理会话。 */
async function connection() {
    const current = (await chrome.storage.session.get(stateKey))[stateKey];
    if (current?.key) {
        return current;
    }
    const profile = (await chrome.storage.local.get(profileKey))[profileKey];
    return profile?.key ? { ...profile, tabs: {}, windows: [], windowId: null } : {};
}

/** 两种存储各写自己的事实。调用者经 change 串行化，断开时先撤销持久设备身份。 */
async function save(state) {
    const { key, pair, sites, preferred } = state;
    await chrome.storage.local.set({ [profileKey]: key ? { key, pair, sites, preferred: preferred ?? null } : null });
    await chrome.storage.session.set({ [stateKey]: state });
}

/** 向本机端点发送固定协议消息。配对码只存在于扩展请求头中。 */
async function exchange(pair, route, body = {}) {
    const response = await fetch("http://127.0.0.1:" + pair.port + "/edge/" + route, {
        method: "POST",
        headers: { Authorization: "Bearer " + pair.secret, "Content-Type": "application/json" },
        cache: "no-store",
        credentials: "omit",
        redirect: "error",
        signal: AbortSignal.timeout(12000),
        body: JSON.stringify(body)
    });
    const result = await response.json();
    if (!response.ok) {
        const error = new Error(result.message ?? "RevMCP HTTP " + response.status);
        error.status = response.status;
        throw error;
    }
    return result;
}

/** 在选定的顶层文档执行扩展里的固定函数，浏览器核对实际 documentId。 */
async function inject(target, func, args = [], world = "ISOLATED") {
    const location = { tabId: target.tabId };
    if (target.documentId) {
        location.documentIds = [target.documentId];
    }
    const [receipt] = await chrome.scripting.executeScript({ target: location, world, func, args });
    if (!receipt?.documentId || receipt.frameId !== 0 || receipt.result === undefined) {
        throw new Error("无法取得标签页主文档，请在普通 HTTP 或 HTTPS 页面重新绑定。");
    }
    return receipt;
}

/** 取消旧文档里的等待与可选的帧采样；文档已被销毁时无需再清理它。 */
async function cancelTarget(target, includeFrames) {
    try {
        await chrome.scripting.executeScript({
            target: { tabId: target.tabId, documentIds: [target.documentId] },
            world: "MAIN", func: cancelPage, args: [includeFrames]
        });
    } catch {
        // 导航或关闭可能先销毁旧文档，注入失败时继续回收浏览器连接。
    }
    if (includeFrames) {
        await inject(target, pageBackground, [0], "MAIN").catch(() => {});
    }
}

/** 回收指定文档的输入和帧采样，浏览器配对及当前测试窗口仍可继续使用。 */
async function releaseTarget(state, tabId = state.target?.tabId) {
    const target = state.target;
    if (!target || target.tabId !== tabId) {
        return;
    }
    state.target = null;
    await save(state);
    const firing = running.get(state.key);
    const operation = firing?.documentId === target.documentId ? firing : null;
    operation?.controller.abort();
    await cancelTarget(target, true);
    if (target.debuggerAttached || target.allowInput) {
        // 取消的输入先尝试松开本轮按键，调试连接随后归还 Edge。
        if (operation) {
            await Promise.race([operation.completion, new Promise(resolve => setTimeout(resolve, 1500))]);
        }
        await chrome.debugger.sendCommand({ tabId }, "Emulation.setFocusEmulationEnabled", { enabled: false }).catch(() => {});
        await chrome.debugger.detach({ tabId }).catch(() => {});
    }
    if (target.restoreDiscard) {
        await chrome.tabs.update(tabId, { autoDiscardable: true }).catch(() => {});
    }
}

/** 在浏览器允许的站点权限内测试新文档，或复用当前标签页的临时授权。 */
async function permissionFor(state, tabId) {
    const url = webUrl((await chrome.tabs.get(tabId)).url);
    const item = state.tabs[tabId];
    if (item?.manualOrigin === url.origin) {
        return { origin: url.origin, allowInput: item.allowInput };
    }
    const rule = state.sites[url.origin];
    if (rule && await chrome.permissions.contains({ origins: [originPattern(url)] })) {
        return { origin: url.origin, allowInput: rule.allowInput };
    }
    throw new Error("请在该网站的扩展面板加入本页，或授权此网站的测试页面自动绑定。");
}

/** 从 Unity 画布观察框架是否已经发布页内测试桥。 */
function hasRevolution() {
    return [...document.querySelectorAll("canvas")].some(canvas => Boolean(canvas.revAutomation?.request));
}

/** 仅向这个获准的 RevGame 正式文档传递隔离启动参数。保持原网址和原标签的活跃状态。 */
async function startTestDocument(target, signal) {
    const debug = { tabId: target.tabId };
    await chrome.debugger.attach(debug, "1.3");
    let identifier;
    try {
        const result = await chrome.debugger.sendCommand(debug, "Page.addScriptToEvaluateOnNewDocument", {
            source: revGameStartSource()
        });
        identifier = result.identifier;
        if (!identifier) {
            throw new Error("Edge 没有登记测试启动脚本。");
        }
        signal.throwIfAborted();
        await chrome.tabs.reload(target.tabId);
        return identifier;
    } catch (error) {
        if (identifier) {
            await chrome.debugger.sendCommand(debug, "Page.removeScriptToEvaluateOnNewDocument", { identifier }).catch(() => {});
        }
        await chrome.debugger.detach(debug).catch(() => {});
        throw error;
    }
}

/** 等待主文档加载。启动重新加载后旧 documentId 即使仍然可读也不能交付。 */
async function loadedDocument(tabId, deadline, signal, previousId = null) {
    while (true) {
        signal.throwIfAborted();
        const tab = await chrome.tabs.get(tabId);
        if (tab.status === "complete" && !tab.pendingUrl && !tab.discarded) {
            const doc = await inject({ tabId }, pageIdentity);
            if (doc.documentId !== previousId) {
                return doc;
            }
        }
        if (Date.now() >= deadline) {
            throw new Error("等待标签页完成加载超时。");
        }
        await new Promise(resolve => setTimeout(resolve, 125));
    }
}

/** 等浏览器完成新页面加载，或等待已加载文档的 Unity 测试桥。 */
async function waitFor(state, tabId, options, signal) {
    const deadline = Date.now() + (options.timeoutMs ?? (options.waitFor === "revolution" ? 90000 : 20000));
    const tab = await chrome.tabs.get(tabId);
    if (tab.discarded) {
        await permissionFor(state, tabId);
        await chrome.tabs.reload(tabId);
    }
    let doc = await loadedDocument(tabId, deadline, signal);
    const permission = await permissionFor(state, tabId);
    const identity = doc => {
        if (webUrl(doc.result.url).origin !== permission.origin) {
            throw new Error("网页已经跳转到不同站点。");
        }
        return { tabId, documentId: doc.documentId, url: doc.result.url, allowInput: permission.allowInput };
    };
    let target = identity(doc);
    if (options.waitFor !== "revolution") {
        return target;
    }

    let preload;
    let prepared = false;
    try {
        const ready = async () => (await inject(target, hasRevolution, [], "MAIN")).result;
        if (!await ready() && options.startTest !== false && isRevGameEntry(target.url) && doc.result.revGame === "available") {
            preload = await startTestDocument(target, signal);
            doc = await loadedDocument(tabId, deadline, signal, target.documentId);
            target = { ...identity(doc), debuggerAttached: true };
        }
        while (!await ready()) {
            signal.throwIfAborted();
            if (Date.now() >= deadline) {
                throw new Error("网页已加载，等待 Revolution 测试会话超时。");
            }
            await new Promise(resolve => setTimeout(resolve, 125));
        }
        prepared = true;
        return { ...target, testSession: true };
    } finally {
        if (preload) {
            const debug = { tabId };
            await chrome.debugger.sendCommand(debug, "Page.removeScriptToEvaluateOnNewDocument", { identifier: preload }).catch(() => {});
            if (!prepared) {
                await chrome.debugger.detach(debug).catch(() => {});
            }
        }
    }
}

/** 发布一个经过 documentId 和站点校验的绑定。输入调试提示只在绑定期间保留。 */
async function attachTarget(state, target, signal) {
    signal?.throwIfAborted();
    let attached = target.debuggerAttached === true;
    try {
        if (target.allowInput && !attached) {
            await chrome.debugger.attach({ tabId: target.tabId }, "1.3");
            attached = true;
        }
        target.debuggerAttached = attached;
        const identity = await inject(target, pageIdentity);
        signal?.throwIfAborted();
        if (webUrl(identity.result.url).origin !== webUrl(target.url).origin) {
            throw new Error("文档已跳转到另一个网站。");
        }
        if (target.testSession) {
            const tab = await chrome.tabs.get(target.tabId);
            if (tab.autoDiscardable === true) {
                await chrome.tabs.update(target.tabId, { autoDiscardable: false });
                target.restoreDiscard = true;
            }
            const reply = await inject(target, pageBackground, [60], "MAIN");
            target.background = reply.result;
        }
        if (target.allowInput && attached) {
            // 文档可以在后台获得 DOM 输入焦点；这里不激活标签页或窗口。
            await chrome.debugger.sendCommand({ tabId: target.tabId }, "Emulation.setFocusEmulationEnabled", { enabled: true }).catch(() => {});
        }
        state.target = target;
        await save(state);
        return {
            tabId: target.tabId, url: identity.result.url, title: identity.result.title, inputEnabled: target.allowInput,
            documentId: target.documentId, visibility: identity.result.visibility, background: target.background ?? null
        };
    } catch (error) {
        if (target.restoreDiscard) {
            await chrome.tabs.update(target.tabId, { autoDiscardable: true }).catch(() => {});
        }
        if (attached) {
            await chrome.debugger.detach({ tabId: target.tabId }).catch(() => {});
        }
        throw error;
    }
}

/** 排队执行会话变更，前一步失败后仍可处理解绑、导航事件和后续任务。 */
function change(operation) {
    const result = changes.then(operation);
    changes = result.catch(() => {});
    return result;
}

/** 按完整网址查找已授权的实际标签。多个相同页面时由调用方传入列表里的 tabId。 */
async function selectTab(state, args) {
    if (args.tabId !== undefined && args.url !== undefined) {
        throw new Error("请选择 tabId 或 url 中的一项。");
    }
    if (args.tabId !== undefined) {
        return chrome.tabs.get(args.tabId);
    }
    const value = args.url ?? state.preferred?.url;
    if (!value) {
        throw new Error("请提供已授权的网页地址或标签编号。");
    }
    const url = webUrl(value);
    if (!state.sites[url.origin] || !await chrome.permissions.contains({ origins: [originPattern(url)] })) {
        throw new Error("该网站还没有自动绑定许可。");
    }
    const tabs = (await chrome.tabs.query({ url: originPattern(url) })).filter(tab => tab.url === url.href);
    const previous = tabs.find(tab => tab.id === state.wanted?.tabId);
    if (previous) {
        return previous;
    }
    if (tabs.length !== 1) {
        throw new Error("授权地址没有唯一已打开的标签，请用 web.tabs.list 读取实际编号。");
    }
    return tabs[0];
}

/** 发布本轮明确指定的页面，顺便记下同一来源重新加载时要恢复的绑定。 */
async function bind(state, args, signal) {
    const tab = await selectTab(state, args);
    state.wanted = null;
    await releaseTarget(state);
    await save(state);
    const target = await waitFor(state, tab.id, args, signal);
    const result = await attachTarget(state, target, signal);
    state.wanted = { tabId: tab.id, origin: webUrl(target.url).origin, waitFor: args.waitFor };
    state.preferred = { url: result.url, waitFor: args.waitFor };
    state.tabs[tab.id] ??= {};
    if (!state.windows.includes(tab.windowId)) {
        state.windows.push(tab.windowId);
    }
    state.windowId ??= tab.windowId;
    await save(state);
    return result;
}

/** 新文档需要新的 documentId。只有之前选中的同站标签会自动恢复，跨站便停止。 */
async function restoreBinding(current, signal) {
    return change(async () => {
        const state = await connection();
        if (state.key !== current.key) {
            throw new Error("浏览器认证已变更。");
        }
        if (state.target && await inject(state.target, pageIdentity).catch(() => null)) {
            return state.target;
        }
        const wanted = state.wanted;
        await releaseTarget(state);
        if (!wanted) {
            return null;
        }
        const tab = await chrome.tabs.get(wanted.tabId).catch(() => null);
        if (!tab || webUrl(tab.pendingUrl ?? tab.url).origin !== wanted.origin) {
            state.wanted = null;
            await save(state);
            return null;
        }
        const target = await waitFor(state, wanted.tabId, { waitFor: wanted.waitFor, timeoutMs: 16000 }, signal);
        await attachTarget(state, target, signal);
        return target;
    });
}

/** 浏览器动作通过 Edge API；页面动作仅使用该工单领取时的实际主文档。 */
async function execute(current, job, signal) {
    if (isTabAction(job.action)) {
        return change(async () => {
            const state = await connection();
            signal.throwIfAborted();
            if (state.key !== current.key) {
                throw new Error("浏览器配对已变更。");
            }
            if (job.action === "web.extension.reload" || job.action === "web.tab.release") {
                state.wanted = null;
                await releaseTarget(state);
                await save(state);
                return { success: true, data: { released: true, paired: true, reloading: job.action === "web.extension.reload" } };
            }
            const data = await runTabAction(job.action, job.payload, job.confirm, {
                state, signal, save: () => save(state), release: tabId => releaseTarget(state, tabId),
                bind: args => bind(state, args, signal)
            });
            return { success: true, data };
        });
    }

    let target;
    try {
        target = await restoreBinding(current, signal);
    } catch (error) {
        if (job.action !== "runtime.capabilities") {
            throw error;
        }
    }
    const args = job.payload;
    const operation = running.get(current.key);
    if (operation?.id === job.id) {
        operation.documentId = target?.documentId;
    }
    if (job.action === "runtime.capabilities") {
        const data = { actions: [], commands: [], gmEnabled: false, edgeTabs: true };
        if (target) {
            try {
                const { result } = await inject(target, callPage, [job.action, args, false], "MAIN");
                if (result.success) {
                    // 页面自报的内容不能覆盖浏览器拓展的范围标记。
                    Object.assign(data, result.data, { edgeTabs: true, edgeInput: target.allowInput, edgeDocumentId: target.documentId });
                }
            } catch {
                // 页面离开时仍能发现浏览器动作，用下一笔绑定重建页面能力。
            }
        }
        return { success: true, data };
    }
    if (!target || (await connection()).target?.documentId !== target.documentId) {
        throw new Error("当前没有有效的网页绑定，请使用 web.tab.bind 或扩展面板绑定。");
    }
    signal.throwIfAborted();
    if (target.testSession && !job.action.startsWith("web.frames.")) {
        target.background = (await inject(target, pageBackground, [60], "MAIN")).result;
    }
    switch (job.action) {
        case "web.capture": {
            const { result } = await inject(target, capturePage, [args.limit ?? 40]);
            return { success: true, data: result };
        }
        case "web.target": {
            const { result } = await inject(target, pageIdentity);
            const tab = await chrome.tabs.get(target.tabId);
            return { success: true, data: {
                ...result, tabId: target.tabId, documentId: target.documentId, active: tab.active,
                inputEnabled: target.allowInput, testSession: target.testSession === true,
                background: target.background ?? null
            } };
        }
        case "web.viewport": {
            const { result } = await inject(target, pageViewport);
            return { success: true, data: result };
        }
        case "web.input": {
            if (!target.allowInput) {
                throw new Error("当前绑定没有授权玩家输入，请在扩展中勾选后重新绑定。");
            }
            const inspect = async () => (await inject(target, pageViewport)).result;
            return { success: true, data: await runInput(target, args.steps, inspect, signal) };
        }
        case "web.dom.snapshot": {
            const { result } = await inject(target, domSnapshot, [args.selector, args.limit]);
            return { success: true, data: result };
        }
        case "web.dom.act": {
            if (!target.allowInput) {
                throw new Error("当前网站没有控件操作许可。");
            }
            const { result } = await inject(target, actOnElement, [args]);
            return { success: true, data: result };
        }
        default:
            return (await inject(target, callPage, [job.action, args, job.confirm], "MAIN")).result;
    }
}

/** 只向领取本笔工单的配对回传结果。网络失败后不重发浏览器变更。 */
async function perform(current, job, operation) {
    let response;
    try {
        response = await execute(current, job, operation.controller.signal);
    } catch (error) {
        response = { success: false, error: "EdgeActionFailed", message: String(error.message ?? error).slice(0, 2000) };
    }
    if (running.get(current.key) === operation) {
        running.delete(current.key);
    }
    try {
        await exchange(current.pair, "result", { key: current.key, id: job.id, response });
        if (job.action === "web.extension.reload" && response.success) {
            // 先让本机代理收到结果，再交给 Edge 重新加载当前已安装扩展。
            chrome.runtime.reload();
        }
    } catch {
        // 回执丢失时不重放本轮浏览器操作。
    }
}

/** 连续领取浏览器工单。执行与取件分开，使跨帧请求仍可收到取消。 */
async function poll() {
    let retryMs = 500;
    while (true) {
        const current = await connection();
        const { key, pair } = current;
        if (!key) {
            return;
        }
        let command;
        try {
            command = await exchange(pair, "poll", { key });
            onlineKey = key;
            retryMs = 500;
        } catch (error) {
            if (onlineKey === key) {
                onlineKey = null;
            }
            await change(async () => {
                const latest = await connection();
                if (latest.key === key) {
                    running.get(key)?.controller.abort();
                    await releaseTarget(latest);
                    if (error.status === 409) {
                        // 心跳租约与设备配对是两件事。转发重启或长时间休眠后用原凭据登记新租约。
                        await exchange(pair, "target", { key }).catch(() => {});
                    }
                }
            });
            await new Promise(resolve => setTimeout(resolve, retryMs));
            retryMs = Math.min(8000, retryMs * 2);
            continue;
        }
        const latest = await connection();
        if (latest.key !== key) {
            continue;
        }
        const active = running.get(key);
        if (command.kind === "run") {
            if (active) {
                const response = { success: false, error: "EdgeBusy", message: "浏览器正在清理上一笔请求。" };
                await exchange(pair, "result", { key, id: command.id, response }).catch(() => {});
            } else {
                const operation = {
                    id: command.id, controller: new AbortController(), completion: null,
                    documentId: isTabAction(command.action) ? null : latest.target?.documentId
                };
                running.set(key, operation);
                operation.completion = perform(latest, command, operation);
            }
        } else if (command.kind === "cancel" && active?.id === command.id) {
            active.controller.abort();
            if (latest.target && active.documentId === latest.target.documentId && command.action !== "web.input") {
                await cancelTarget(latest.target, command.action === "web.frames.start");
            }
        }
    }
}

/** 立即启动取件，并在 MV3 worker 被回收后重新进入。 */
function wake() {
    if (!pump) {
        pump = poll().finally(async () => {
            pump = null;
            // 重配对可能与前一轮退出交错。若新会话已经写入，立即恢复取件。
            if ((await connection()).key) {
                wake();
            }
        });
    }
}

/** 向面板返回浏览器连接和页面绑定的可见状态。 */
function visible(state) {
    return { paired: Boolean(state.key), connected: Boolean(state.key && state.key === onlineKey),
        target: state.target?.url, input: state.target?.allowInput };
}

/** 断开浏览器配对并归还当前页面的调试器。已打开的标签让用户自己处理。 */
async function disconnect(state) {
    if (state.key) {
        running.get(state.key)?.controller.abort();
        await releaseTarget(state);
        await save({});
        onlineKey = null;
        await chrome.alarms.clear(wakeAlarm);
        await exchange(state.pair, "target", { key: null }).catch(() => {});
    }
}

/** 处理扩展面板里的用户动作。网页本身没有权限触发加入新标签或授权站点。 */
async function handle(message) {
    if (message.op === "status") {
        return visible(await connection());
    }
    if (message.op === "capture") {
        return (await inject({ tabId: message.tabId }, capturePage, [40])).result;
    }
    return change(async () => {
        const state = await connection();
        if (message.op === "pair") {
            const match = /^(\d{1,5})\.([a-f0-9]{48})$/.exec(message.code.trim());
            if (!match || Number(match[1]) < 1 || Number(match[1]) > 65535) {
                throw new Error("请输入 edge-pair.txt 中的完整配对码。");
            }
            const pair = { port: Number(match[1]), secret: match[2] };
            await exchange(pair, "pair");
            const { windowId } = await chrome.tabs.get(message.tabId);
            await disconnect(state);
            const next = { pair, windowId, windows: [windowId], tabs: {}, sites: {}, key: crypto.randomUUID() };
            await exchange(pair, "target", { key: next.key });
            await save(next);
            onlineKey = next.key;
            await chrome.alarms.create(wakeAlarm, { periodInMinutes: 0.5 });
            wake();
            return visible(next);
        }
        if (message.op === "disconnect") {
            await disconnect(state);
            return visible({});
        }
        if (message.op === "unbind") {
            state.wanted = null;
            await releaseTarget(state);
            await save(state);
            return visible(state);
        }
        if (message.op !== "bind" || !state.key) {
            throw new Error("请先配对本机 RevMCP。");
        }
        const tab = await chrome.tabs.get(message.tabId);
        const doc = await inject({ tabId: tab.id }, pageIdentity);
        const url = webUrl(doc.result.url);
        const allowInput = message.allowInput === true;
        if (message.siteOrigin !== undefined && message.siteOrigin !== url.origin) {
            throw new Error("授权时的网页已更换网站，请重新打开扩展面板。");
        }
        await releaseTarget(state);
        state.tabs[tab.id] = { ...state.tabs[tab.id], manualOrigin: url.origin, closed: false, allowInput };
        if (!state.windows.includes(tab.windowId)) {
            state.windows.push(tab.windowId);
        }
        if (message.siteOrigin === url.origin) {
            const granted = await chrome.permissions.contains({ origins: [originPattern(url)] });
            if (!granted) {
                throw new Error("Edge 没有授予这个网站的自动绑定权限。");
            }
            state.sites[url.origin] = { allowInput };
        }
        await attachTarget(state, { tabId: tab.id, documentId: doc.documentId, url: url.href, allowInput });
        state.wanted = { tabId: tab.id, origin: url.origin, waitFor: "document" };
        state.preferred = { url: url.href, waitFor: "document" };
        await save(state);
        return visible(state);
    });
}

/** 清除被关闭或替换的旧标签身份，保留已关标记供 finally 幂等回收。 */
function forget(tabId, closed, verifyLoading = false) {
    void change(async () => {
        const state = await connection();
        if (closed && state.wanted?.tabId === tabId) {
            state.wanted = null;
            await save(state);
        }
        if (closed && state.tabs?.[tabId]) {
            state.tabs[tabId].closed = true;
            await save(state);
        }
        if (state.target?.tabId === tabId) {
            if (verifyLoading) {
                // 排队事件可能来自上一轮导航。只有本次绑定的 documentId 仍有效才保留。
                const tab = await chrome.tabs.get(tabId).catch(() => null);
                if (tab?.status === "complete" && !tab.discarded
                        && await inject(state.target, pageIdentity).catch(() => null)) {
                    return;
                }
            }
            await releaseTarget(state, tabId);
        }
    });
}

// 页面加载或被丢弃后重建绑定。浏览器级配对和登记仍然可用。
chrome.tabs.onUpdated.addListener((tabId, info) => {
    if (info.status === "loading" || info.discarded === true) {
        forget(tabId, false, true);
    }
});
chrome.tabs.onRemoved.addListener(tabId => forget(tabId, true));
chrome.tabs.onReplaced.addListener((_added, removed) => forget(removed, true));
chrome.debugger.onDetach.addListener(({ tabId }, reason) => {
    if (reason === "canceled_by_user" && Number.isInteger(tabId)) {
        void change(async () => {
            const state = await connection();
            if (state.wanted?.tabId === tabId) {
                state.wanted = null;
                await save(state);
            }
            await releaseTarget(state, tabId);
        });
    }
});
chrome.alarms.onAlarm.addListener(alarm => {
    if (alarm.name === wakeAlarm) {
        wake();
    }
});
chrome.runtime.onMessage.addListener((message, sender, respond) => {
    if (sender.url !== chrome.runtime.getURL("popup.html")) {
        return false;
    }
    handle(message).then(data => respond({ ok: true, data }), error => respond({ ok: false, error: error.message }));
    return true;
});

/** Worker 被浏览器重新启动时主动续租。扩展本地凭据只允许受信任的扩展上下文读取。 */
async function startWorker() {
    await chrome.storage.local.setAccessLevel({ accessLevel: "TRUSTED_CONTEXTS" });
    const active = await change(async () => {
        const state = await connection();
        if (!state.key) {
            return false;
        }
        // 旧会话尚在时先持久化，后续扩展 reload 和浏览器启动都走相同的恢复流程。
        await save(state);
        await chrome.alarms.create(wakeAlarm, { periodInMinutes: 0.5 });
        return true;
    });
    if (active) {
        wake();
    }
}

chrome.runtime.onStartup.addListener(() => { void startWorker().catch(() => {}); });
chrome.runtime.onInstalled.addListener(() => { void startWorker().catch(() => {}); });
void startWorker().catch(() => {});
