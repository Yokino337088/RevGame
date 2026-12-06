import { originPattern, webUrl } from "./tabs.js";

// 面板只持有这一次可见采集的结果。关闭面板不会停止已确认的 RevMCP 标签页。
let snapshot = null;
// 浏览器打开面板时的标签页用于采集及获准的绑定。
const [tab] = await chrome.tabs.query({ active: true, currentWindow: true });

/** 取扩展自己声明的控件。页面标题与 URL 仅以文本填入。 */
const byId = id => document.getElementById(id);

/** 通过 Service Worker 执行受控操作，面板关闭后已绑定的轮询仍可运行。 */
async function send(op, options = {}) {
    const reply = await chrome.runtime.sendMessage({ op, tabId: tab?.id, ...options });
    if (!reply?.ok) {
        throw new Error(reply?.error ?? "Edge 扩展没有返回结果。");
    }
    return reply.data;
}

/** 分别显示成功和出错状态，并恢复操作按钮。 */
async function show(button, line, action) {
    button.disabled = true;
    line.textContent = "";
    line.dataset.error = "false";
    try {
        await action();
    } catch (error) {
        line.dataset.error = "true";
        line.textContent = error.message;
    } finally {
        button.disabled = false;
    }
}

/** 渲染显式选择的连接状态及当前绑定地址。 */
function showTarget(state) {
    byId("bind").disabled = !state.paired || !tab;
    byId("unbind").disabled = !state.target;
    byId("disconnect").disabled = !state.paired;
    byId("target").textContent = state.target ? `已绑定 ${state.target}${state.input ? "，已允许玩家输入" : ""}`
        : state.connected ? "已认证在线，获准网页可以自动绑定。"
            : state.paired ? "已保留认证，等待 RevMCP 自动恢复连接。" : "未配对";
}

/** 导出一个当前采集的媒体文件。权限从这一点击申请，浏览器显示正常另存界面。 */
async function saveMedia(url) {
    if (!await chrome.permissions.request({ permissions: ["downloads"] })) {
        throw new Error("下载权限尚未授权。");
    }
    await chrome.downloads.download({ url, saveAs: true });
    byId("capture-status").textContent = "已交给 Edge 下载。";
}

/** 以可见链接展示媒体。仅普通媒体文件提供浏览器直接下载按钮。 */
function showCapture(data) {
    snapshot = data;
    byId("export").hidden = false;
    byId("capture-status").textContent = `${data.media.length} 个媒体链接，${data.links.length} 个网页链接，${data.resources.length} 条资源记录`;
    const list = byId("media-list");
    list.replaceChildren();
    for (const media of data.media) {
        const row = document.createElement("li");
        const link = document.createElement("a");
        link.href = media.url;
        link.textContent = new URL(media.url).pathname.split("/").filter(Boolean).at(-1) || new URL(media.url).host;
        link.title = media.url;
        link.target = "_blank";
        link.rel = "noopener";
        row.append(link);
        if (media.kind === "file") {
            const button = document.createElement("button");
            button.type = "button";
            button.className = "secondary";
            button.textContent = "下载";
            button.addEventListener("click", () => show(button, byId("capture-status"), () => saveMedia(media.url)));
            row.append(button);
        }
        list.append(row);
    }
}

/** 把已采集的 JSON 交给 Edge 保存，及时归还临时对象 URL。 */
function saveSnapshot() {
    const url = URL.createObjectURL(new Blob([JSON.stringify(snapshot, null, 2)], { type: "application/json" }));
    const link = document.createElement("a");
    link.href = url;
    link.download = "revolution-edge-capture.json";
    link.click();
    setTimeout(() => URL.revokeObjectURL(url), 5000);
}

byId("page-title").textContent = tab?.title || "当前标签页";
byId("capture").disabled = !tab;
byId("capture").addEventListener("click", event => show(event.currentTarget, byId("capture-status"), async () => showCapture(await send("capture"))));
byId("save").addEventListener("click", saveSnapshot);
byId("pair-form").addEventListener("submit", event => {
    event.preventDefault();
    const code = byId("pair-code");
    show(event.submitter, byId("test-status"), async () => {
        showTarget(await send("pair", { code: code.value }));
        code.value = "";
    });
});
byId("bind").addEventListener("click", event => show(event.currentTarget, byId("test-status"), async () => {
    const options = { allowInput: byId("allow-input").checked };
    if (byId("allow-site").checked) {
        // 在本次用户点击里仅请求当前网站。worker 会再次核对文档的实际 origin。
        const site = webUrl(tab?.url);
        if (!await chrome.permissions.request({ origins: [originPattern(site)] })) {
            throw new Error("暂未授权此网站，可取消勾选后单独绑定当前页。");
        }
        options.siteOrigin = site.origin;
    }
    showTarget(await send("bind", options));
}));
byId("unbind").addEventListener("click", async event => {
    await show(event.currentTarget, byId("test-status"), () => send("unbind"));
    showTarget(await send("status"));
});
// 断开只撤销扩展会话，已创建的浏览器标签仍由用户决定是否保留。
byId("disconnect").addEventListener("click", async event => {
    await show(event.currentTarget, byId("test-status"), () => send("disconnect"));
    showTarget(await send("status"));
});
showTarget(await send("status"));
