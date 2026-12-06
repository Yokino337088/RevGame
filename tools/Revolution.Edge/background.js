import { callPage, cancelPage, capturePage, pageIdentity, pageViewport } from "./page.js";
import { runInput } from "./input.js";
import { isTabAction, originPattern, runTabAction, webUrl } from "./tabs.js";

// 配对的浏览器会话和当前文档分别持有。换页只会撤销文档绑定。
const stateKey = "edgeConnection";
// MV3 worker 休眠后用浏览器闹钟恢复已授权的取件循环。
const wakeAlarm = "rev-edge";
// 串行保存浏览器操作、面板绑定和标签页事件，避免旧事件覆盖新记录。
let changes = Promise.resolve();
// 单个 worker 每次只取一个会话的工单。
let pump = null;
// 浏览器会话内的在途工单和取消控制器。
const running = new Map();

/** 读取仅存在于当前 Edge 会话的配对状态。 */
async function connection() {
    return (await chrome.storage.session.get(stateKey))[stateKey] ?? {};
}

/** 更新浏览器会话及当前文档。调用者必须经 change 串行化。 */
function save(state) {
    return chrome.storage.session.set({ [stateKey]: state });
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
        throw new Error(result.message ?? "RevMCP HTTP " + response.status);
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
    if (target.allowInput) {
        // 取消的输入先尝试松开本轮按键，调试连接随后归还 Edge。
        if (operation) {
            await Promise.race([operation.completion, new Promise(resolve => setTimeout(resolve, 1500))]);
        }
        await chrome.debugger.detach({ tabId }).catch(() => {});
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

/** 等浏览器完成新页面加载，或等待已加载文档的 Unity 测试桥。 */
async function waitFor(state, tabId, options, signal) {
    const deadline = Date.now() + (options.timeoutMs ?? 20000);
    let tab;
    do {
        signal.throwIfAborted();
        tab = await chrome.tabs.get(tabId);
        if (tab.status === "complete" && !tab.pendingUrl) {
            break;
        }
        await new Promise(resolve => setTimeout(resolve, 125));
    } while (Date.now() < deadline);
    if (tab.status !== "complete" || tab.pendingUrl) {
        throw new Error("等待标签页完成加载超时。");
    }
    const permission = await permissionFor(state, tabId);
    const doc = await inject({ tabId }, pageIdentity);
    if (webUrl(doc.result.url).origin !== permission.origin) {
        throw new Error("网页已经跳转。请为实际加载的网站重新授权。");
    }
    const target = { tabId, documentId: doc.documentId, url: doc.result.url, allowInput: permission.allowInput === true };

    if (options.waitFor === "revolution") {
        while (true) {
            signal.throwIfAborted();
            if ((await inject(target, hasRevolution, [], "MAIN")).result) {
                break;
            }
            if (Date.now() >= deadline) {
                throw new Error("网页已加载，等待 Revolution 页内测试桥超时。");
            }
            await new Promise(resolve => setTimeout(resolve, 125));
        }
    }
    return target;
}

/** 发布一个经过 documentId 和站点校验的绑定。输入调试提示只在绑定期间保留。 */
async function attachTarget(state, target, signal) {
    signal?.throwIfAborted();
    let attached = false;
    try {
        if (target.allowInput) {
            await chrome.debugger.attach({ tabId: target.tabId }, "1.3");
            attached = true;
        }
        const identity = await inject(target, pageIdentity);
        signal?.throwIfAborted();
        if (webUrl(identity.result.url).origin !== webUrl(target.url).origin) {
            throw new Error("文档已跳转到另一个网站。");
        }
        state.target = target;
        await save(state);
        return { tabId: target.tabId, url: identity.result.url, title: identity.result.title, inputEnabled: target.allowInput };
    } catch (error) {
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

/** 浏览器动作通过 Edge API；页面动作仅使用该工单领取时的实际主文档。 */
async function execute(current, job, signal) {
    if (isTabAction(job.action)) {
        return change(async () => {
            const state = await connection();
            signal.throwIfAborted();
            if (state.key !== current.key) {
                throw new Error("浏览器配对已变更。");
            }
            const data = await runTabAction(job.action, job.payload, job.confirm, {
                state, signal, save: () => save(state), release: tabId => releaseTarget(state, tabId),
                bind: async (tabId, args) => {
                    // 新测试页绑定失败时，后续的 GM 不应落到前一页。
                    await releaseTarget(state);
                    const target = await waitFor(state, tabId, args, signal);
                    return attachTarget(state, target, signal);
                }
            });
            return { success: true, data };
        });
    }

    const target = current.target;
    const args = job.payload;
    if (job.action === "runtime.capabilities") {
        const data = { actions: [], commands: [], gmEnabled: false, edgeTabs: true };
        if (target) {
            try {
                const { result } = await inject(target, callPage, [job.action, args, false], "MAIN");
                if (result.success) {
                    // 页面自报的内容不能覆盖浏览器拓展的范围标记。
                    Object.assign(data, result.data, { edgeTabs: true, edgeInput: target.allowInput });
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
    switch (job.action) {
        case "web.capture": {
            const { result } = await inject(target, capturePage, [args.limit ?? 40]);
            return { success: true, data: result };
        }
        case "web.target": {
            const { result } = await inject(target, pageIdentity);
            return { success: true, data: { ...result, tabId: target.tabId, inputEnabled: target.allowInput } };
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
    running.delete(current.key);
    await exchange(current.pair, "result", { key: current.key, id: job.id, response }).catch(() => {});
}

/** 连续领取浏览器工单。执行与取件分开，使跨帧请求仍可收到取消。 */
async function poll() {
    while (true) {
        const current = await connection();
        const { key, pair } = current;
        if (!key) {
            return;
        }
        let command;
        try {
            command = await exchange(pair, "poll", { key });
        } catch {
            await change(async () => {
                const latest = await connection();
                if (latest.key === key) {
                    running.get(key)?.controller.abort();
                    await releaseTarget(latest);
                    await save({});
                }
            });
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
    return { paired: Boolean(state.key), target: state.target?.url, input: state.target?.allowInput };
}

/** 断开浏览器配对并归还当前页面的调试器。已打开的标签让用户自己处理。 */
async function disconnect(state) {
    if (state.key) {
        running.get(state.key)?.controller.abort();
        await releaseTarget(state);
        await save({});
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
            await chrome.alarms.create(wakeAlarm, { periodInMinutes: 0.5 });
            wake();
            return visible(next);
        }
        if (message.op === "disconnect") {
            await disconnect(state);
            return visible({});
        }
        if (message.op === "unbind") {
            await releaseTarget(state);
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
        return visible(state);
    });
}

/** 清除被关闭或替换的旧标签身份，保留已关标记供 finally 幂等回收。 */
function forget(tabId, closed, verifyLoading = false) {
    void change(async () => {
        const state = await connection();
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
        forget(tabId, false);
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
