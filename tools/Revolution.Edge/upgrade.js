import { originPattern, webUrl } from "./tabs.js";

// 这个扩展内部页面可在旧 worker 还活着时读取同一个扩展的会话存储，完成一次性迁移。
const sessionKey = "edgeConnection";
const profileKey = "edgeDevice";
const revGame = webUrl("https://yokino337088.github.io/RevGame/");
const result = document.querySelector("#result");
const button = document.querySelector("#upgrade");
const input = document.querySelector("#pair-file");
const consent = document.querySelector("#keep-revgame");

/** 读取同一扩展已有的设备身份。配对文件是当前用户明确选择的本机输入。 */
async function existing() {
    return (await chrome.storage.local.get(profileKey))[profileKey]
        ?? (await chrome.storage.session.get(sessionKey))[sessionKey];
}

/** 从本机小文件内解析固定回环端口和凭据，不把内容放到地址栏、界面或日志。 */
async function selectedPair() {
    const file = input.files[0];
    if (!file || file.size > 256) {
        throw new Error("请选择 RevMCP 生成的 edge-pair.txt。");
    }
    const match = /^(\d{1,5})\.([a-f0-9]{48})$/.exec((await file.text()).trim());
    if (!match || Number(match[1]) < 1 || Number(match[1]) > 65535) {
        throw new Error("本机配对文件格式无效。");
    }
    return { port: Number(match[1]), secret: match[2] };
}

/** 在扩展内部的固定请求中恢复原设备租约；错误信息不返回凭据。 */
async function authenticate(pair, key) {
    const response = await fetch(`http://127.0.0.1:${pair.port}/edge/target`, {
        method: "POST", headers: { Authorization: "Bearer " + pair.secret, "Content-Type": "application/json" },
        body: JSON.stringify({ key }), credentials: "omit", cache: "no-store", redirect: "error",
        signal: AbortSignal.timeout(5000)
    });
    if (!response.ok) {
        throw new Error("本机 RevMCP 没有接受设备认证，请核对选择的配对文件。");
    }
}

const previous = await existing();
document.querySelector("#pair-label").hidden = false;
consent.checked = await chrome.permissions.contains({ origins: [originPattern(revGame)] });
result.textContent = previous?.pair ? "已找到设备认证。" : "请选择一个现有本机配对文件。";
button.addEventListener("click", async () => {
    button.disabled = true;
    try {
        const allowRevGame = consent.checked && await chrome.permissions.request({ origins: [originPattern(revGame)] });
        const incoming = input.files.length > 0;
        const pair = incoming ? await selectedPair() : previous?.pair ?? await selectedPair();
        const key = incoming ? crypto.randomUUID() : previous?.key ?? crypto.randomUUID();
        await authenticate(pair, key);
        const sites = { ...previous?.sites };
        if (allowRevGame) {
            sites[revGame.origin] = { allowInput: true };
        }
        await chrome.storage.local.setAccessLevel({ accessLevel: "TRUSTED_CONTEXTS" });
        await chrome.storage.local.set({
            [profileKey]: { key, pair, sites, preferred: previous?.preferred ?? null }
        });
        result.textContent = "认证已保留，正在重新加载。";
        chrome.runtime.reload();
    } catch (error) {
        result.textContent = error.message;
        button.disabled = false;
    }
});
