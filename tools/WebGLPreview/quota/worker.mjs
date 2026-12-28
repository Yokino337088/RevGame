import { permittedFiles } from "./manifest.mjs";

// 仅信任随 Worker 发布的资源公钥，CI 与 tools/UnityCI/asset_public_key.txt 对照。
const assetModulus = "oenh+zV8atVWZkq5PeuQyNwWidL+45qNA2nu4DDs4SaQukzKKOmD7mHRLUvAwM7bHfbIbViERlr9jd2RB2nG9Rwqcs0D8IN//kipNKbPU7lmxpf9MgrHHEp7GLhj5qwehNMssA/aEHTCbSCGiODJuNqACdO5nGjqCVfAcfYBX9tUjRBkd6+aHGa437uPsGZRl+uhN5+dMRjTfCN3TGJd+iaT7ZQcXrBE8VTDe49zhv0idF1eEwVzeEuvWhImw661kK18qGjwjh1bJUfUyHRW/L7Pbp1dwd3J/3px+dTH6S7GHzEk6z5/gOA2nNNB8H9B3E+AyqTXC/AKD2wF65L4ADsIOIBJNhBa9c9J8qK++zMyG4dTvVfIdhiT550cc1eGZAyz4K+63l6GKk/CVxzRH0XLw6C+cUqVI+N0396Sb0ExA9AZZ7WEXyNZnL6dj3ePQb25UIiC3pzYlPLriCLkANEtRUTZgVe2JX0Lg85Ro5+G4N8Vm613EhkH5uDWuODH";
// 网页与原生分包使用独立月度预算。大文件由 GitHub 交付，服务只读取清单。
const site = "https://yokino337088.github.io";
const limit = 70_000_000_000;
const raw = "https://raw.githubusercontent.com/Yokino337088/RevGame";
// 软限速与月度耗尽分开，Lite 原有退避会读取 Retry-After，网页端等待后重试。
function slowDown(native)
{
    const response = reply(native ? 429 : 503, { allowed: false, reason: "cooldown" });
    response.headers.set("Retry-After", "3");
    response.headers.set("Access-Control-Expose-Headers", "Retry-After");
    return response;
}

// 每日轮换匿名键，不转发原始 IP。优先按网络挡突发，同一出口下的不同资源互不占用重复次数。
async function sourceKey(request)
{
    const address = request.headers.get("CF-Connecting-IP");
    if (!address)
    {
        return "";
    }
    const day = new Date().toISOString().slice(0, 10);
    const hash = await crypto.subtle.digest("SHA-256", new TextEncoder().encode(day + "/" + address));
    return Array.from(new Uint8Array(hash, 0, 16), value => value.toString(16).padStart(2, "0")).join("");
}

// 仅保存活跃窗口。实例回收或淘汰时恢复为按整包预扣，绝不放宽月度硬上限。
function remember(map, key, state)
{
    map.delete(key);
    if (map.size >= 8192)
    {
        map.delete(map.keys().next().value);
    }
    map.set(key, state);
}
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
        // 仅在加载未缓存清单时限制不同版本的探测，正常多包并发共用同一个 Promise。
        this.lookups = new Map();
        this.visits = new Map();
        this.transfers = new Map();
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
            const address = base + "/manifests/" + version + ".json";
            const network = request.headers.get("X-Rev-Source");
            if (network && !this.catalogs.has(address))
            {
                const time = Date.now();
                const window = this.lookups.get(network);
                const lookup = window && time < window.end ? window : { count: 0, end: time + 60000 };
                if (lookup.count >= 12)
                {
                    return slowDown(true);
                }
                lookup.count++;
                remember(this.lookups, network, lookup);
            }
            let catalog;
            try
            {
                catalog = await this.nativeFiles(address, version);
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
            // 新申请按整包计费。已获准的同文件断点在下面检查是否仍处于接续窗口。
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
        // 清单读取之后直到写入完成不再 await，避免并发请求重复消耗同一笔额度。
        const now = Date.now();
        const source = request.headers.get("X-Rev-Source");
        const hash = file ? file[4] : digest;
        const key = source + "/" + hash;
        const previous = this.transfers.get(key);
        const recent = previous && now < previous.until;
        const range = /^bytes=(\d+)-$/.exec(request.headers.get("Range") || "");
        const offset = range ? Number(range[1]) : 0;
        // 只有已预扣的同一包、有效且前进的断点能沿用许可，不能靠首次伪造 Range 少交预算。
        const resume = file && recent && offset > previous.offset && offset < bytes && previous.resumes < 16;
        if (source && bytes && !resume)
        {
            // 大量不同包的首次请求不扣重复预算。同一出口可连续重复下载约八份完整网页。
            const state = this.visits.get(source) || { credit: 2000000000, at: now };
            const credit = Math.min(2000000000, state.credit + Math.max(0, now - state.at) * 2000);
            if (recent && (credit < bytes || previous.tokens + (now - previous.at) / 10000 < 1))
            {
                return slowDown(Boolean(file));
            }
            remember(this.visits, source, { credit: recent ? credit - bytes : credit, at: now });
        }
        if (resume)
        {
            previous.offset = offset;
            previous.resumes++;
            return redirectOrStop(307, destination);
        }
        const { used } = this.sql.exec("SELECT used FROM budget WHERE id=1").one();
        if (used >= limit || used + bytes > limit)
        {
            return file ? redirectOrStop(401) : reply(429, { allowed: false, used, limit });
        }
        if (bytes > 0)
        {
            this.sql.exec("UPDATE budget SET used=used+? WHERE id=1", bytes);
            if (source)
            {
                // 允许共享网络下多台设备和正常重连，持续重复申请时每十秒恢复一次。
                const tokens = recent ? Math.min(20, previous.tokens + (now - previous.at) / 10000) : 20;
                remember(this.transfers, key, { tokens: tokens - 1, at: now, until: now + 900000,
                    offset: offset < bytes ? offset : 0, resumes: 0 });
            }
        }
        return file ? redirectOrStop(307, destination) : reply(200, {
            allowed: true, used: used + bytes, limit, rateProtected: Boolean(source)
        });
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

    // 一次许可只访问固定提交的已知文件。V1 仍限可选包，V2 核心文件必须有专用签名许可。
    async readNative(address, version)
    {
        const platform = address.slice(raw.length + 1).split("/")[1];
        const bytes = await this.catalogBytes(address, 1048576);
        const proof = () => this.catalogBytes(address.replace(/\.json$/, ".sig"), 1024);
        return permittedFiles(bytes, version, platform, proof, assetModulus);
    }

    // 回源只读取清单或小型签名，不传递玩家地址、请求头和下载目标。
    async catalogBytes(address, maximum)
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
        try
        {
            if (!response)
            {
                throw new Error("catalog-network");
            }
            if (!response.ok || Number(response.headers.get("content-length")) > maximum)
            {
                throw new Error("catalog-" + response.status);
            }
            const bytes = await response.arrayBuffer();
            if (bytes.byteLength === 0 || bytes.byteLength > maximum)
            {
                throw new Error("catalog-size");
            }
            return bytes;
        }
        finally
        {
            clearTimeout(timeout);
        }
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
        const source = await sourceKey(request);
        const nativePath = url.pathname.startsWith("/lite/");
        const file = bundlePath.exec(url.pathname);
        const sha = file ? file[4] : url.searchParams.get("sha");
        const headers = new Headers();
        if (source)
        {
            headers.set("X-Rev-Source", source);
            const prefix = (nativePath ? "lite/" : "web/") + source;
            const range = request.headers.get("Range");
            if (file && range && /^bytes=\d{1,12}-$/.test(range))
            {
                headers.set("Range", range);
            }
            // 分开计数续传和从头下载；不允许随机参数、切换提交或更改大小绕过同一文件限速。
            const repeated = (file || url.pathname === "/reserve") && sha && /^[a-f0-9]{64}$/.test(sha);
            const limiter = repeated ? env.REPEATS : env.LOOKUPS;
            const key = repeated ? prefix + "/" + sha + (headers.has("Range") ? "/resume" : "") : prefix;
            if (!(await env.BURST.limit({ key: prefix })).success || !(await limiter.limit({ key })).success)
            {
                return slowDown(nativePath);
            }
        }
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
                return await native.fetch("https://internal" + url.pathname, { redirect: "manual", headers });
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
        return budget.fetch("https://internal/?sha=" + digest, { headers });
    }
};
