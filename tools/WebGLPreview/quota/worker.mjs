// 网页与原生分包使用独立月度预算。大文件由 GitHub 交付，服务只读取清单。
const site = "https://yokino337088.github.io";
const limit = 70_000_000_000;
const raw = "https://raw.githubusercontent.com/Yokino337088/RevGame";
// 只允许本仓库固定提交的 PC 和 Android 内容寻址包。
const bundlePath = /^\/lite\/([a-f0-9]{64})\/([a-f0-9]{40})\/(PC|Android)\/bundles\/([a-f0-9]{64})\.ab$/;

// 旧下载器对 429 会无限重试。使用它识别的终止状态，禁止缓存授权跳转。
function redirectOrStop(status, destination, reason)
{
    const headers = { "Cache-Control": "private, no-store" };
    if (reason)
    {
        headers["X-Rev-Reason"] = reason;
    }
    if (destination)
    {
        headers.Location = destination;
    }
    return new Response(null, { status, headers });
}

// 允许正式站点读取响应，禁止中间缓存复用上次许可。
function reply(status, data)
{
    return Response.json(data, { status, headers: {
        "Access-Control-Allow-Origin": site, "Cache-Control": "no-store"
    } });
}

// 每月使用独立的 SQLite 计数器，同一实例的同步操作之间不会插入其他请求。
export class PagesBudget
{
    // 初始化一次，不保存玩家身份、存档或请求日志。
    constructor(ctx)
    {
        this.catalogs = new Map();
        this.sql = ctx.storage.sql;
        this.sql.exec("CREATE TABLE IF NOT EXISTS budget (id INTEGER PRIMARY KEY, used INTEGER NOT NULL)");
        this.sql.exec("INSERT OR IGNORE INTO budget VALUES (1, 0)");
    }

    // 在下载前扣除本次缺失文件的发布字节数。中断和重试按保守值累计。
    async fetch(request)
    {
        const url = new URL(request.url);
        const file = bundlePath.exec(url.pathname);
        const digest = url.searchParams.get("sha");
        let bytes = 0;
        let destination;
        if (file)
        {
            const [, version, commit, platform, hash] = file;
            const base = raw + "/" + commit + "/" + platform;
            let catalog;
            try
            {
                catalog = await this.nativeFiles(base + "/manifests/" + version + ".json", version);
            }
            catch (error)
            {
                // 仅回传固定诊断代号，不公开内部异常或调用信息。
                return redirectOrStop(410, null, /^catalog-(\d+|digest|network)$/.test(error.message) ? error.message : "catalog-invalid");
            }
            bytes = catalog.get(hash);
            if (!Number.isSafeInteger(bytes) || bytes <= 0 || bytes > 104857600)
            {
                return redirectOrStop(410, null, "unknown-bundle");
            }
            // Raw 有可能忽略 Range 并返回整包，续传同样按完整文件保守预扣。
            destination = base + "/bundles/" + hash + ".ab";
        }
        else if (digest)
        {
            // 只相信站点发布的大小。并发首次下载共用一次清单请求，换版后允许刷新。
            if (!this.files || (!this.files.has(digest) && Date.now() >= this.refreshAfter))
            {
                this.pending ??= this.loadFiles().finally(() => { this.pending = null; });
                await this.pending;
            }
            bytes = this.files.get(digest);
            if (!Number.isSafeInteger(bytes) || bytes < 1 || bytes > 100 * 1024 * 1024)
            {
                return reply(409, { allowed: false });
            }
        }
        const { used } = this.sql.exec("SELECT used FROM budget WHERE id=1").one();
        if (used >= limit || used + bytes > limit)
        {
            return file ? redirectOrStop(401) : reply(429, { allowed: false, used, limit });
        }
        if (bytes > 0)
        {
            this.sql.exec("UPDATE budget SET used=used+? WHERE id=1", bytes);
        }
        return file ? redirectOrStop(307, destination) : reply(200, { allowed: true, used: used + bytes, limit });
    }

    // 按不可变地址合并同版并发读取，限制驻留版本，失败后允许重试。
    async nativeFiles(address, version)
    {
        if (!this.catalogs.has(address))
        {
            if (this.catalogs.size >= 12)
            {
                this.catalogs.delete(this.catalogs.keys().next().value);
            }
            this.catalogs.set(address, this.readNative(address, version).catch(error =>
            {
                this.catalogs.delete(address);
                throw error;
            }));
        }
        return this.catalogs.get(address);
    }

    // 清单字节必须匹配签名目录指定的版本。内置文件不允许走分包入口。
    async readNative(address, version)
    {
        // 固定提交在 Raw 边缘节点暂时不可用时，分支同名清单也必须通过下方完整摘要校验。
        const controller = new AbortController();
        const timeout = setTimeout(() => controller.abort(), 20000);
        const options = { redirect: "manual", signal: controller.signal };
        let response = await fetch(address, options).catch(() => null);
        if (!response?.ok)
        {
            const branch = address.replace(/\/RevGame\/[0-9a-f]{40}\//, "/RevGame/game-assets/");
            response = await fetch(branch, options).catch(() => null);
        }
        // Raw 发生瞬时故障时只通过 GitHub 内容接口取小清单，不代理玩家的大包。
        if (!response || response.status >= 500)
        {
            const [commit, ...parts] = address.slice(raw.length + 1).split("/");
            const api = "https://api.github.com/repos/Yokino337088/RevGame/contents/" + parts.join("/") + "?ref=" + commit;
            response = await fetch(api, { ...options, headers: {
                "Accept": "application/vnd.github.raw+json", "User-Agent": "RevGame-Lite-Catalog"
            } }).catch(() => null);
        }
        clearTimeout(timeout);
        if (!response)
        {
            throw new Error("catalog-network");
        }
        if (!response.ok || Number(response.headers.get("content-length")) > 1048576)
        {
            throw new Error("catalog-" + response.status);
        }
        const bytes = await response.arrayBuffer();
        const digest = new Uint8Array(await crypto.subtle.digest("SHA-256", bytes));
        if (Array.from(digest, b => b.toString(16).padStart(2, "0")).join("") !== version)
        {
            throw new Error("catalog-digest");
        }
        const plan = JSON.parse(new TextDecoder().decode(bytes));
        return new Map(plan.files.filter(item => item.groups.length).map(item => [item.sha256, item.size]));
    }

    // 发布时生成，不从客户端接受下载 URL。
    async loadFiles()
    {
        const response = await fetch(site + "/RevGame/rev-files.json", { redirect: "error", cache: "no-store" });
        if (!response.ok)
        {
            throw new Error("无法读取发布清单");
        }
        const files = await response.json();
        this.files = new Map(files.map(file => [file.sha, file.size]));
        this.refreshAfter = Date.now() + 30000;
    }
}

export default {
    // GET 仅读状态。预扣只接受正式网页请求的文件摘要。
    async fetch(request, env)
    {
        const url = new URL(request.url);
        const month = new Date().toISOString().slice(0, 7);
        if (request.method === "GET" && url.pathname.startsWith("/lite/"))
        {
            // 编辑器预览要求清单与分包根地址同源，清单仍由项目公钥验证。
            const latest = /^\/lite\/game-assets\/(PC|Android)\/latest\.json$/.exec(url.pathname);
            if (latest)
            {
                return redirectOrStop(307, raw + "/game-assets/" + latest[1] + "/latest.json" + url.search);
            }
            if (url.pathname !== "/lite/status" && !bundlePath.test(url.pathname))
            {
                return redirectOrStop(404);
            }
            try
            {
                const native = env.QUOTA.get(env.QUOTA.idFromName("lite-" + month));
                return await native.fetch("https://internal" + url.pathname, { redirect: "manual" });
            }
            catch
            {
                return redirectOrStop(410, null, "service");
            }
        }
        const read = request.method === "GET" && url.pathname === "/status";
        const digest = read ? "" : url.searchParams.get("sha");
        if (!read && (request.method !== "POST" || url.pathname !== "/reserve" ||
            request.headers.get("Origin") !== site || !/^[a-f0-9]{64}$/.test(digest)))
        {
            return reply(400, { allowed: false });
        }
        const budget = env.QUOTA.get(env.QUOTA.idFromName(month));
        return budget.fetch("https://internal/?sha=" + digest);
    }
};
