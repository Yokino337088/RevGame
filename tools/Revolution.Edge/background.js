import { callPage, cancelPage, capturePage, pageIdentity, pageViewport } from "./page.js";
import { runInput } from "./input.js";

// 配对及文档租约只保存在当前 Edge 会话。系统重启后需要重新确认目标。
const stateKey = "edgeConnection";
// MV3 回收工作线程后，这个闹钟会在同一浏览器会话内恢复轮询。
const wakeAlarm = "rev-edge";
// 绑定、换页与解绑按顺序提交，旧的标签事件不能摘掉新的绑定。
let changes = Promise.resolve();
// 同一个服务线程只维持一个取件循环。
let pump = null;
// 按文档租约辨认正在执行的请求，取消回执只到原请求。
const running = new Map();

/** 读取当前浏览器会话内的绑定。 */
async function connection() {
    return (await chrome.storage.session.get(stateKey))[stateKey] ?? {};
}

/** 与本机 RevMCP 通讯，密钥只存在于扩展的请求头中。 */
async function exchange(pair, route, body = {}) {
    const response = await fetch(`http://127.0.0.1:${pair.port}/edge/${route}`, {
        method: "POST",
        headers: { Authorization: `Bearer ${pair.secret}`, "Content-Type": "application/json" },
        cache: "no-store",
        credentials: "omit",
        redirect: "error",
        signal: AbortSignal.timeout(12000),
        body: JSON.stringify(body)
    });
    const result = await response.json();
    if (!response.ok) {
        throw new Error(result.message ?? `RevMCP HTTP ${response.status}`);
    }
    return result;
}

/** 在旧或新租约指定的顶层文档执行固定函数，浏览器拒绝已关闭或已更换的文档。 */
async function inject(target, func, args = [], world = "ISOLATED") {
    const location = { tabId: target.tabId };
    if (target.documentId) {
        location.documentIds = [target.documentId];
    }
    const [receipt] = await chrome.scripting.executeScript({ target: location, world, func, args });
    if (!receipt?.documentId || receipt.frameId !== 0 || receipt.result === undefined) {
        throw new Error("无法取得标签页主文档，请在普通 HTTPS 或 HTTP 页面重新绑定。");
    }
    return receipt;
}

/** 发取消信号给仍在原文档中的请求。关闭文档导致注入失败时，它的 Unity 实例已由浏览器回收。 */
async function cancelTarget(target, includeFrames) {
    try {
        // executeScript 的返回契约需要一个明确值。
        await chrome.scripting.executeScript({
            target: { tabId: target.tabId, documentIds: [target.documentId] },
            world: "MAIN",
            func: cancelPage,
            args: [includeFrames]
        });
    } catch {
        // 关闭、刷新及跳转都可能先于取消到达原文档。
    }
}

/** 先清理页内请求和输入，再撤下 Edge 调试连接及代理租约。 */
async function detach(current) {
    if (current.target) {
        const operation = running.get(current.target.key);
        if (operation) {
            operation.controller.abort();
        }
        await cancelTarget(current.target, true);
        if (current.target.allowInput) {
            // 给正在被取消的输入机会先松开按键，再归还浏览器的调试连接。
            if (operation) {
                await Promise.race([operation.completion, new Promise(resolve => setTimeout(resolve, 1500))]);
            }
            await chrome.debugger.detach({ tabId: current.target.tabId }).catch(() => {});
        }
        await exchange(current.pair, "target", { key: null }).catch(() => {});
    }
}

/** 延后一笔用户状态变更，让导航事件和面板按钮共享同一顺序。 */
function change(operation) {
    const result = changes.then(operation);
    changes = result.catch(() => {});
    return result;
}

/** 将浏览器回执交给领取该请求的同一租约。连接中断时保持一个请求只执行一次。 */
async function perform(current, job, signal) {
    const target = current.target;
    let response;
    try {
        if (job.action === "web.capture") {
            const { result } = await inject(target, capturePage, [job.payload.limit ?? 40]);
            response = { success: true, data: result };
        } else if (job.action === "web.target") {
            const { result } = await inject(target, pageIdentity);
            response = { success: true, data: { ...result, tabId: target.tabId, inputEnabled: target.allowInput } };
        } else if (job.action === "web.viewport") {
            const { result } = await inject(target, pageViewport);
            response = { success: true, data: result };
        } else if (job.action === "web.input") {
            if (!target.allowInput) {
                throw new Error("当前绑定没有授权玩家输入，请在扩展中勾选后重新绑定。");
            }
            // 输入和页面采集共用 documentId 校验，不跟随测试中打开的新标签页。
            const inspect = async () => (await inject(target, pageViewport)).result;
            response = { success: true, data: await runInput(target, job.payload.steps, inspect, signal) };
        } else {
            const { result } = await inject(target, callPage, [job.action, job.payload, job.confirm], "MAIN");
            if (job.action === "runtime.capabilities" && result.success) {
                result.data.edgeInput = target.allowInput;
            }
            response = result;
        }
    } catch (error) {
        response = { success: false, error: "EdgeActionFailed", message: String(error.message ?? error).slice(0, 2000) };
    }
    // 当前动作已经结束。服务器收到回执后可以立即派发下一笔。
    running.delete(target.key);
    try {
        await exchange(current.pair, "result", { key: target.key, id: job.id, response });
    } catch {
        // RevMCP 可能先取消或关闭，浏览器已执行的调用不重发。
    }
}

/** 从本机取当前租约的请求。执行与取件分开，跨帧动作仍能收到取消。 */
async function poll() {
    while (true) {
        const current = await connection();
        const key = current.target?.key;
        if (!key) {
            return;
        }
        let command;
        try {
            command = await exchange(current.pair, "poll", { key });
        } catch {
            // 转发已断开，旧租约不再可用。回收调试器、正在等待的动作及帧钩子。
            await change(async () => {
                const latest = await connection();
                if (latest.target?.key === key) {
                    await chrome.storage.session.set({ [stateKey]: { pair: latest.pair } });
                    await detach(latest);
                }
            });
            return;
        }
        if ((await connection()).target?.key !== key) {
            continue;
        }
        const active = running.get(key);
        if (command.kind === "run") {
            if (active) {
                // 旧请求可能已在代理超时，但浏览器仍在释放调试器。给新请求明确回执。
                const response = { success: false, error: "EdgeBusy", message: "浏览器仍在清理上一笔请求。" };
                await exchange(current.pair, "result", { key, id: command.id, response }).catch(() => {});
            } else {
                const controller = new AbortController();
                const operation = { id: command.id, controller, completion: null };
                running.set(key, operation);
                operation.completion = perform(current, command, controller.signal);
            }
        } else if (command.kind === "cancel" && active?.id === command.id) {
            active.controller.abort();
            if (command.action !== "web.input") {
                await cancelTarget(current.target, command.action === "web.frames.start");
            }
        }
    }
}

/** 初次绑定立即取件，浏览器回收线程时由闹钟再次唤醒。 */
function wake() {
    pump ??= poll().finally(() => {
        pump = null;
    });
}

/** 丢弃指定标签的旧文档租约。导航发生后需从新文档确认。 */
function invalidate(tabId) {
    void change(async () => {
        const current = await connection();
        if (current.target?.tabId === tabId) {
            await chrome.storage.session.set({ [stateKey]: { pair: current.pair } });
            await detach(current);
        }
    });
}

/** 处理来自扩展面板的明确用户操作。网页无法发这些消息。 */
async function handle(message) {
    if (message.op === "capture") {
        return (await inject({ tabId: message.tabId }, capturePage, [40])).result;
    }
    if (message.op === "status") {
        const { pair, target } = await connection();
        return { paired: Boolean(pair), target: target?.url, input: target?.allowInput };
    }
    return change(async () => {
        const current = await connection();
        if (message.op === "pair") {
            const match = /^(\d{1,5})\.([a-f0-9]{48})$/.exec(message.code.trim());
            if (!match || Number(match[1]) < 1 || Number(match[1]) > 65535) {
                throw new Error("请输入 edge-pair.txt 中的完整配对码。");
            }
            const pair = { port: Number(match[1]), secret: match[2] };
            await exchange(pair, "pair");
            await detach(current);
            await chrome.storage.session.set({ [stateKey]: { pair } });
            return { paired: true };
        }
        if (message.op === "unbind") {
            await chrome.storage.session.set({ [stateKey]: { pair: current.pair } });
            await detach(current);
            return { paired: Boolean(current.pair) };
        }
        if (message.op !== "bind" || !current.pair) {
            throw new Error("请先配对本机 RevMCP。");
        }
        const doc = await inject({ tabId: message.tabId }, pageIdentity);
        if (!/^https?:\/\//.test(doc.result.url)) {
            throw new Error("只可以绑定普通 HTTP 或 HTTPS 标签页。");
        }
        const target = {
            key: crypto.randomUUID(), tabId: message.tabId, documentId: doc.documentId, url: doc.result.url,
            allowInput: message.allowInput === true
        };
        await chrome.storage.session.set({ [stateKey]: { pair: current.pair } });
        await detach(current);
        let attached = false;
        try {
            if (target.allowInput) {
                // 绑定时就打开调试提示。后续测坐标、输入和采样共享稳定的视口。
                await chrome.debugger.attach({ tabId: target.tabId }, "1.3");
                attached = true;
                await inject(target, pageIdentity);
            }
            await exchange(current.pair, "target", { key: target.key });
            await chrome.storage.session.set({ [stateKey]: { pair: current.pair, target } });
        } catch (error) {
            if (attached) {
                await chrome.debugger.detach({ tabId: target.tabId }).catch(() => {});
            }
            throw error;
        }
        await chrome.alarms.create(wakeAlarm, { periodInMinutes: 0.5 });
        wake();
        return { paired: true, target: target.url, input: target.allowInput };
    });
}

// 捕获页面重载、关闭或替换，停止把自动化请求交给旧页面。
chrome.tabs.onUpdated.addListener((tabId, info) => {
    if (info.status === "loading") {
        invalidate(tabId);
    }
});
chrome.tabs.onRemoved.addListener(invalidate);
chrome.tabs.onReplaced.addListener((_added, removed) => invalidate(removed));
chrome.debugger.onDetach.addListener(({ tabId }, reason) => {
    if (reason === "canceled_by_user" && Number.isInteger(tabId)) {
        invalidate(tabId);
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
