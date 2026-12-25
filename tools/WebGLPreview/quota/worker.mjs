// 只提供 Pages 试玩预算，游戏资源和存档都不经过这个服务。
const site = "https://yokino337088.github.io";
const limit = 70_000_000_000;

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
        this.sql = ctx.storage.sql;
        this.sql.exec("CREATE TABLE IF NOT EXISTS budget (id INTEGER PRIMARY KEY, used INTEGER NOT NULL)");
        this.sql.exec("INSERT OR IGNORE INTO budget VALUES (1, 0)");
    }

    // 在下载前扣除本次缺失文件的发布字节数。中断和重试按保守值累计。
    async fetch(request)
    {
        const digest = new URL(request.url).searchParams.get("sha");
        let bytes = 0;
        if (digest)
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
            return reply(429, { allowed: false, used, limit });
        }
        if (bytes > 0)
        {
            this.sql.exec("UPDATE budget SET used=used+? WHERE id=1", bytes);
        }
        return reply(200, { allowed: true, used: used + bytes, limit });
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
        const read = request.method === "GET" && url.pathname === "/status";
        const digest = read ? "" : url.searchParams.get("sha");
        if (!read && (request.method !== "POST" || url.pathname !== "/reserve" ||
            request.headers.get("Origin") !== site || !/^[a-f0-9]{64}$/.test(digest)))
        {
            return reply(400, { allowed: false });
        }
        const month = new Date().toISOString().slice(0, 7);
        const budget = env.QUOTA.get(env.QUOTA.idFromName(month));
        return budget.fetch("https://internal/?sha=" + digest);
    }
};
