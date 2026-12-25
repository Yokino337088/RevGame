// 发布器在同一份脚本前注入 files、endpoint 和 version。只代理本项目列出的游戏文件。
const root = self.registration.scope;
const storeName = "RevGame.Pages.Content.v1";
const resources = new Map(files.map(file => [new URL(file.path, root).href, file]));
const active = new Map();

// 新版立即接管首页，让首次打开也能按内容缓存。
self.addEventListener("install", event => event.waitUntil(self.skipWaiting()));
self.addEventListener("activate", event => event.waitUntil(self.clients.claim()));

// 仅清理本项目已不在清单中的资源，不操作 Unity 的 IndexedDB 存档。
async function prune()
{
    const cache = await caches.open(storeName);
    const keep = new Set(files.map(key));
    for (const request of await cache.keys())
    {
        if (!keep.has(request.url))
        {
            await cache.delete(request);
        }
    }
}

// 以摘要跨版本复用相同文件，避免目录版号变化导致全部 AB 失效。
function key(file)
{
    return root + "__rev_cache__/" + file.sha;
}

// 只重试明确的短时限速。避免额度耗尽或许可响应丢失时重复预扣。
async function reserve(file)
{
    for (let attempt = 0; ; attempt++)
    {
        const response = await fetch(endpoint + "/reserve?sha=" + file.sha, {
            method: "POST", cache: "no-store", credentials: "omit", signal: AbortSignal.timeout(12000)
        }).catch(() => null);
        const delay = Number(response?.headers.get("Retry-After"));
        if (response?.status !== 503 || !(delay > 0) || attempt >= 4)
        {
            return response;
        }
        // 略微错开同一时间挂起的并发文件。
        await new Promise(resolve => setTimeout(resolve, Math.min(delay, 10) * 1000 + Math.random() * 300));
    }
}

// 缺包才发起许可申请，拒绝时通知网页显示完整版入口。
async function download(file, request)
{
    const cache = await caches.open(storeName).catch(() => null);
    const hit = await cache?.match(key(file)).catch(() => null);
    if (hit)
    {
        return hit;
    }
    const permit = await reserve(file);
    if (!permit?.ok || !(await permit.json()).allowed)
    {
        return new Response("", { status: permit?.status === 429 ? 429 : 503 });
    }
    const response = await fetch(request);
    if (response.status !== 200)
    {
        return response;
    }
    // 验证下载的实际内容，避免把过期的 CDN 响应写到新摘要下。
    const bytes = await response.arrayBuffer();
    const digest = new Uint8Array(await crypto.subtle.digest("SHA-256", bytes));
    const sha = Array.from(digest, b => b.toString(16).padStart(2, "0")).join("");
    if (sha !== file.sha)
    {
        return new Response("", { status: 502 });
    }
    const result = new Response(bytes, { headers: {
        "Content-Type": file.path.includes(".wasm?") ? "application/wasm" :
            response.headers.get("Content-Type") || "application/octet-stream",
        "Content-Length": String(bytes.byteLength)
    } });
    // 空间不足时允许本次加载，但不把未写入的文件标为已缓存。
    if (cache)
    {
        await cache.put(key(file), result.clone()).catch(() => {});
    }
    return result;
}

// 合并首屏预载、Unity 和多标签页对同一内容的并发请求。
async function serve(file, event)
{
    if (!active.has(file.sha))
    {
        active.set(file.sha, download(file, event.request).finally(() => active.delete(file.sha)));
    }
    const result = await active.get(file.sha);
    if (!result.ok && event.clientId)
    {
        const client = await self.clients.get(event.clientId);
        client?.postMessage({ type: "rev-denied", status: result.status });
    }
    return result.clone();
}

// 首页、状态接口、其他仓库和存档均不在拦截范围中。
self.addEventListener("fetch", event =>
{
    const address = new URL(event.request.url);
    if (address.href.startsWith(root + "StreamingAssets/"))
    {
        address.search = "";
    }
    const file = resources.get(address.href);
    if (file && event.request.method === "GET")
    {
        event.respondWith(serve(file, event));
    }
});

// 页面必须确认控制器清单与当前版本一致，再启动 Unity。
self.addEventListener("message", event =>
{
    if (event.data === "rev-version")
    {
        event.ports[0].postMessage(version);
        event.waitUntil(prune().catch(() => {}));
    }
});
