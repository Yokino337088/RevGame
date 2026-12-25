// 复用真实 Pages 转换器，验证正式首页和测试入口继续共享同一套发布文件。
import assert from "node:assert/strict";
import { createHash, webcrypto } from "node:crypto";
import { spawnSync } from "node:child_process";
import { mkdtempSync, mkdirSync, readFileSync, readdirSync, rmSync, writeFileSync } from "node:fs";
import { tmpdir } from "node:os";
import { join } from "node:path";
import { fileURLToPath } from "node:url";
import test from "node:test";
import vm from "node:vm";
import quota, { PagesBudget } from "./quota/worker.mjs";

// 使用同一常驻对象模拟同出口玩家，避免只验证每次新建对象的冷路径。
test("完整网页可一次申请全部文件，重复刷同一资源不再扣款", async () =>
{
    let used = 0;
    const budget = new PagesBudget({ storage: { sql: {
        exec(query, bytes)
        {
            if (query.startsWith("UPDATE"))
            {
                used += bytes;
            }
            return { one: () => ({ used }) };
        }
    } } });
    budget.files = new Map(Array.from({ length: 130 }, (_, index) => [String(index), 1000]));
    // 首次完整加载与多个同网玩家的常规申请均允许。
    function permit(index, source = "shared")
    {
        return budget.fetch(new Request("https://internal/?sha=" + index, { headers: { "X-Rev-Source": source } }));
    }
    for (let index = 0; index < 130; index++)
    {
        assert.equal((await permit(index)).status, 200);
    }
    for (let index = 1; index < 20; index++)
    {
        assert.equal((await permit(0)).status, 200);
    }
    const limited = await permit(0);
    assert.equal(limited.status, 503);
    assert.equal(limited.headers.get("Retry-After"), "3");
    assert.equal(used, 149000);
    assert.equal((await permit(1)).status, 200);
    assert.equal((await permit(0, "another")).status, 200);
});

// 从公网入口一路传递断点和匿名来源，重复请求不会破坏已预扣文件的继续下载。
test("Lite 首次 Range 要扣款，前进断点沿用许可，短时限速后仍能续传", async () =>
{
    let used = 0;
    const sha = "e".repeat(64);
    const url = "https://example.org/lite/" + "a".repeat(64) + "/" + "c".repeat(40) + "/PC/bundles/" + sha + ".ab";
    const budget = new PagesBudget({ storage: { sql: {
        exec(query, bytes)
        {
            if (query.startsWith("UPDATE"))
            {
                used += bytes;
            }
            return { one: () => ({ used }) };
        }
    } } });
    // 只替代外部清单读取，保留同版 Promise 合并和版本探测限制。
    budget.readNative = async () => new Map([[sha, 5000]]);
    const pass = { limit: async () => ({ success: true }) };
    const env = { BURST: pass, REPEATS: pass, QUOTA: {
        idFromName: name => name,
        get: () => ({ fetch: (address, options) => budget.fetch(new Request(address, options)) })
    } };
    // 仅使用文档保留地址，无真实网络请求。
    function send(offset)
    {
        const headers = { "CF-Connecting-IP": "192.0.2.1", Range: "bytes=" + offset + "-" };
        return quota.fetch(new Request(url, { headers }), env);
    }
    assert.equal((await send(100)).status, 307);
    assert.equal(used, 5000);
    assert.equal((await send(300)).status, 307);
    assert.equal(used, 5000);
    for (let index = 1; index < 20; index++)
    {
        assert.equal((await send(300)).status, 307);
    }
    const refused = await send(300);
    assert.equal(refused.status, 429);
    assert.equal(refused.headers.get("Location"), null);
    assert.equal(refused.headers.get("Retry-After"), "3");
    assert.equal((await send(900)).status, 307);
    assert.equal(used, 100000);
    env.BURST = { limit: async () => ({ success: false }) };
    assert.equal((await send(1500)).status, 429);
    env.BURST = pass;
    assert.equal((await send(1500)).status, 307);
    assert.equal(used, 100000);
});

// 两个平台共用分包计数，网页计数独立。拒绝请求不能返回原件地址。
test("Lite 跨平台预算、续传、内置包和网页隔离", async () =>
{
    const counters = new Map();
    const digest = "a".repeat(64);
    const revision = "b".repeat(40);
    const version = "c".repeat(64);
    const origin = "https://revgame-quota-yokino.pages.dev";
    // 模拟仅有一个可选包的已核验清单和各月独立的存储。
    const env = { QUOTA: {
        idFromName(name) { return name; },
        get(name)
        {
            const budget = new PagesBudget({ storage: { sql: {
                exec(query, bytes)
                {
                    if (query.startsWith("UPDATE"))
                    {
                        counters.set(name, (counters.get(name) || 0) + bytes);
                    }
                    return { one: () => ({ used: counters.get(name) || 0 }) };
                }
            } } });
            budget.nativeFiles = async () => new Map([[digest, 1234]]);
            return { fetch: address => budget.fetch(new Request(address)) };
        }
    } };
    // 使用与播放器相同的固定版本路径，禁止测试访问真实网络。
    function request(platform, hash = digest)
    {
        return quota.fetch(new Request(origin + "/lite/" + version + "/" + revision + "/" +
            platform + "/bundles/" + hash + ".ab", { headers: { Range: "bytes=300-" } }), env);
    }
    for (const platform of ["Android", "PC"])
    {
        const response = await request(platform);
        assert.equal(response.status, 307);
        assert.match(response.headers.get("Cache-Control"), /no-store/);
        assert.equal(response.headers.get("Location"), "https://raw.githubusercontent.com/Yokino337088/RevGame/" +
            revision + "/" + platform + "/bundles/" + digest + ".ab");
    }
    assert.equal((await request("PC", "d".repeat(64))).status, 410);
    assert.equal((await request("WebGL")).status, 404);
    assert.equal((await (await quota.fetch(new Request(origin + "/lite/status"), env)).json()).used, 2468);
    assert.equal((await (await quota.fetch(new Request(origin + "/status"), env)).json()).used, 0);
    const [key] = counters.keys();
    counters.set(key, 69999999999);
    const denied = await request("Android");
    assert.equal(denied.status, 401);
    assert.equal(denied.headers.get("Location"), null);
    assert.equal(counters.get(key), 69999999999);
});

// 用内存替身检查月度边界，不连接正式计数器。
test("预扣不越过月度额度，达到阈值时停止新会话", async () =>
{
    let used = 69999999990;
    const budget = new PagesBudget({ storage: { sql: {
        exec(query, bytes)
        {
            if (query.startsWith("UPDATE"))
            {
                used += bytes;
            }
            return { one: () => ({ used }) };
        }
    } } });
    budget.files = new Map([["large", 11], ["exact", 10]]);
    assert.equal((await budget.fetch(new Request("https://internal/?sha=large"))).status, 429);
    assert.equal(used, 69999999990);
    assert.equal((await budget.fetch(new Request("https://internal/?sha=exact"))).status, 200);
    assert.equal((await budget.fetch(new Request("https://internal/"))).status, 429);
});

// 模拟两个不同版号下的同一 AB，验证缓存命中不发许可请求、不下载文件。
test("相同包跨目录版号复用，缺包超额时拦截", async () =>
{
    const source = readFileSync(new URL("./pages-cache.js", import.meta.url), "utf8");
    const scope = "https://example.org/RevGame/";
    const sha = createHash("sha256").update("asset").digest("hex");
    const stored = new Map();
    const requests = [];
    const events = {};
    // 缓存只提供资源接口，不提供任何访问玩家存档的能力。
    const cache = {
        async match(key) { return stored.get(key)?.clone(); },
        async put(key, value) { stored.set(key, value); }
    };
    const files = ["first", "next", "changed"].map(name => ({
        path: "StreamingAssets/" + name + "/WebGL/example", sha: name === "changed" ? "0".repeat(64) : sha
    }));
    vm.runInNewContext(source, {
        files, URL, Response, crypto: webcrypto, AbortSignal, endpoint: "https://budget.example.org",
        self: { registration: { scope }, addEventListener(type, fn) { events[type] = fn; } },
        caches: { open: async () => cache },
        async fetch(request)
        {
            requests.push(request);
            if (typeof request === "string")
            {
                return request.endsWith(sha) ? Response.json({ allowed: true }) : new Response("", { status: 429 });
            }
            return new Response("asset");
        }
    });
    // 先完成首次加载，再换版读取相同摘要。
    function load(file)
    {
        let result;
        events.fetch({ request: new Request(scope + file.path), respondWith(value) { result = value; } });
        return result;
    }
    assert.equal(await (await load(files[0])).text(), "asset");
    assert.equal(await (await load(files[1])).text(), "asset");
    assert.equal(requests.length, 2);
    assert.equal((await load(files[2])).status, 429);
    assert.equal(requests.length, 3);
});

// 模拟短时限速与恢复，使用虚拟定时器，不对公网接口发请求。
test("网页短时限速自动重试，月度不足不再申请", async () =>
{
    const script = readFileSync(new URL("./pages-cache.js", import.meta.url), "utf8");
    let calls = 0;
    const delays = [];
    const context = vm.createContext({
        self: { registration: { scope: "https://example.org/RevGame/" }, addEventListener() {} },
        files: [], endpoint: "https://budget.example.org", AbortSignal,
        setTimeout(callback, delay) { delays.push(delay); callback(); },
        async fetch()
        {
            calls++;
            if (calls === 1)
            {
                return new Response("", { status: 503, headers: { "Retry-After": "3" } });
            }
            return calls === 2 ? Response.json({ allowed: true }) : new Response("", { status: 429 });
        }
    });
    vm.runInContext(script, context);
    assert.equal((await context.reserve({ sha: "first" })).status, 200);
    assert.equal((await context.reserve({ sha: "next" })).status, 429);
    assert.equal(calls, 3);
    assert.equal(delays.length, 1);
    assert.ok(delays[0] >= 3000 && delays[0] < 3300);
});

// 达到额度时连 Loader 都不能启动，避免在提示玩家之前下载引擎。
test("超额时直接显示完整版入口", async () =>
{
    const panel = { parentElement: { hidden: true }, querySelector: () => ({}) };
    let loaded = false;
    const entry = readFileSync(new URL("./pages-entry.js", import.meta.url), "utf8");
    await vm.runInNewContext(entry + "\nstartPages({}, 'https://budget.example.org', 'test', []);", {
        location: { origin: "https://yokino337088.github.io" }, AbortSignal,
        document: { querySelector: () => panel, body: { append() { loaded = true; } } },
        fetch: async () => new Response("", { status: 429 })
    });
    assert.equal(loaded, false);
    assert.equal(panel.parentElement.hidden, false);
    assert.match(panel.innerHTML, /RevGame\/releases/);
});

/** 准备最小 WebGL 成品，引擎文件和 AB 不含项目资源。 */
function setup(context) {
    const root = mkdtempSync(join(tmpdir(), "revgame-pages-"));
    context.after(() => rmSync(root, { recursive: true, force: true }));
    const source = join(root, "build");
    const build = join(source, "Build");
    const webgl = join(source, "StreamingAssets", "WebGL");
    mkdirSync(build, { recursive: true });
    mkdirSync(webgl, { recursive: true });
    for (const name of ["Game.loader.js", "Game.framework.js", "Game.data", "Game.wasm"]) {
        writeFileSync(join(build, name), name);
    }
    const ab = Buffer.from("AB");
    const digest = createHash("sha256").update(ab).digest("hex");
    writeFileSync(join(webgl, "WebGL"), ab);
    writeFileSync(join(webgl, "first"), ab);
    writeFileSync(join(webgl, "BuildManifest.json"),
        JSON.stringify({ platform: "WebGL", mainSha256: digest, bundles: [{ name: "first", sha256: digest }] }));
    writeFileSync(join(source, "index.html"), `<!doctype html>
<head><meta name="revgame-automation" content="available"></head>
<script>
const buildUrl = "Build/";
const streamingAssetsUrl = "StreamingAssets";
const config = {dataUrl: buildUrl + "Game.data", frameworkUrl: buildUrl + "Game.framework.js", codeUrl: buildUrl + "Game.wasm"};
loader.src = buildUrl + "Game.loader.js";
document.body.append(loader);
</script>`);
    return { source, site: join(root, "site") };
}

test("同一份正式构建生成独立测试页，两个入口使用相同文件和版本", context => {
    const { source, site } = setup(context);
    const converter = fileURLToPath(new URL("./prepare-github-pages.mjs", import.meta.url));
    const reply = spawnSync(process.execPath, [converter, source, site], { encoding: "utf8" });
    assert.equal(reply.status, 0, reply.stderr);
    const player = readFileSync(join(site, "index.html"), "utf8");
    // 入口和控制器共用版本，四份引擎文件、平台主包和单个样例 AB 都需登记。
    const files = JSON.parse(readFileSync(join(site, "rev-files.json"), "utf8"));
    assert.equal(files.length, 6);
    for (const file of files)
    {
        const bytes = readFileSync(join(site, file.path.split("?")[0]));
        assert.equal(file.size, bytes.length);
        assert.equal(file.sha, createHash("sha256").update(bytes).digest("hex"));
    }
    const worker = readFileSync(join(site, "rev-cache.js"), "utf8");
    assert.ok(player.includes(worker.match(/version = "([a-f0-9]{64})"/)[1]));
    new vm.Script(worker);
    const testPage = readFileSync(join(site, "automation", "index.html"), "utf8");
    assert.match(player, /content="available"/);
    assert.doesNotMatch(player, /<base href=/);
    assert.equal(testPage, player.replace('content="available">', 'content="isolated">')
        .replace("<head>", '<head><base href="../">\n  '));
    assert.deepEqual(readdirSync(join(site, "automation")), ["index.html"]);
});

test("正式模板按设备和窗口大小分配像素，获准的测试启动使用内存存档", () => {
    const template = readFileSync(new URL(
        "../../RevGame_Client/UnityProject/RevGame.Unity/Assets/WebGLTemplates/RevGameFullscreen/index.html", import.meta.url), "utf8");
    const script = template.match(/<script>([\s\S]+)<\/script>/)[1]
        .replace(/#if\b[^\n]*\n[\s\S]*?#endif[^\n]*\n/g, "")
        .replace(/\{\{\{ JSON\.stringify\(\w+\) \}\}\}/g, '"RevGame"')
        .replace(/\{\{\{ [A-Z_]+ \}\}\}/g, "fixture.js");
    /** 模拟网页启动，保留画布事件入口供调整窗口和发送 Unity 档位。 */
    function startup({ testRequested = false, marker = "available", dpr = 2, cores = 8, memory = 8, touch = false } = {}) {
        const url = new URL("https://yokino337088.github.io/RevGame/");
        // 固定 CSS 大小起步。测试跨窗口时修改这里，再触发正式的 resize 监听。
        const viewport = { width: 1920, height: 1080 };
        // 记录实际注册的大小变化和战斗档位回调。
        const events = new Map();
        const canvas = { getBoundingClientRect: () => viewport, addEventListener: (type, listener) => events.set(type, listener),
            setAttribute(key, value) { this[key] = value; } };
        const element = { addEventListener() {} };
        let loader;
        let configuration;
        const context = {
            URL, location: url, devicePixelRatio: dpr,
            navigator: { hardwareConcurrency: cores, deviceMemory: memory },
            matchMedia: query => ({ matches: query === "(pointer: coarse)" && touch, addEventListener() {} }),
            revGameAutomationStart: testRequested,
            addEventListener: (type, listener) => events.set(type, listener),
            requestAnimationFrame: callback => callback(),
            document: {
                baseURI: url.href, body: { append(node) { loader = node; } }, addEventListener() {},
                querySelector(selector) {
                    if (selector === "#unity-canvas") {
                        return canvas;
                    }
                    return selector === 'meta[name="revgame-automation"]' ? { content: marker } : { ...element };
                },
                createElement: () => ({})
            },
            createUnityInstance(_canvas, config) {
                configuration = config;
                return Promise.resolve({});
            }
        };
        context.window = context;
        vm.runInNewContext(script, context);
        loader.onload();
        assert.equal(context.location.href, url.href);
        return { configuration, canvas, viewport, events };
    }
    const ordinary = startup();
    assert.equal(ordinary.canvas.width, 3840);
    assert.equal(ordinary.canvas.height, 2160);
    assert.equal(ordinary.configuration.arguments, undefined);
    assert.equal(ordinary.configuration.unityFileSystemInit, undefined);
    const isolated = startup({ testRequested: true });
    assert.deepEqual(Array.from(isolated.configuration.arguments), ["-revTestSession"]);
    assert.equal(isolated.canvas["data-rev-automation"], "enabled");
    assert.equal(typeof isolated.configuration.unityFileSystemInit, "function");
    assert.equal(startup({ marker: "isolated" }).canvas["data-rev-automation"], "enabled");

    // 原生 1080p、CPU 或内存受限的高 DPI 桌面、触屏分别保留 900p 上限。
    for (const options of [{ dpr: 1 }, { cores: 4 }, { memory: 4 }, { touch: true }]) {
        const { canvas } = startup(options);
        assert.deepEqual([canvas.width, canvas.height], [1600, 900]);
    }

    // 旧策略在 2560×1080 处翻档。只拖宽一个物理像素时，新缓冲也应该只变几个像素。
    const desktop = startup({ dpr: 1 });
    desktop.viewport.width = 2559;
    desktop.events.get("resize")();
    const nearWidth = desktop.canvas.width;
    const nearHeight = desktop.canvas.height;
    desktop.viewport.width = 2560;
    desktop.events.get("resize")();
    assert.ok(desktop.canvas.width >= nearWidth && desktop.canvas.width - nearWidth < 5);
    assert.ok(desktop.canvas.height >= nearHeight && desktop.canvas.height - nearHeight < 5);
    assert.ok(desktop.canvas.width * desktop.canvas.height > 1600 * 900);
    assert.ok(desktop.canvas.width < 2560);
    const normalWidth = desktop.canvas.width;
    desktop.events.get("revgame:pixel-budget")({ detail: 1280 * 720 });
    assert.ok(desktop.canvas.width < normalWidth);
    desktop.events.get("revgame:pixel-budget")({ detail: 0 });
    assert.equal(desktop.canvas.width, normalWidth);
    desktop.viewport.height = 1440;
    desktop.events.get("resize")();
    assert.deepEqual([desktop.canvas.width, desktop.canvas.height], [2560, 1440]);

    // 战斗档位在 4K 下已收到。窗口缩小时使用该档，收到退场信号后恢复默认。
    ordinary.events.get("revgame:pixel-budget")({ detail: 1280 * 720 });
    assert.deepEqual([ordinary.canvas.width, ordinary.canvas.height], [3840, 2160]);
    ordinary.viewport.width = 960;
    ordinary.viewport.height = 540;
    ordinary.events.get("resize")();
    assert.deepEqual([ordinary.canvas.width, ordinary.canvas.height], [1280, 720]);
    ordinary.events.get("revgame:pixel-budget")({ detail: 0 });
    assert.deepEqual([ordinary.canvas.width, ordinary.canvas.height], [1600, 900]);

    // 低预算桌面也给大厅与遮挡层完整物理像素。两者交接时不会恢复一帧战斗缓冲。
    const constrained = startup({ dpr: 2, cores: 4, memory: 4 });
    const notify = (owner, enabled) => constrained.events.get("revgame:background-pixels")({ detail: { owner, enabled } });
    assert.deepEqual([constrained.canvas.width, constrained.canvas.height], [1600, 900]);
    notify(0, true);
    constrained.events.get("revgame:pixel-budget")({ detail: 1280 * 720 });
    assert.deepEqual([constrained.canvas.width, constrained.canvas.height], [3840, 2160]);
    notify(42, true);
    notify(0, false);
    assert.deepEqual([constrained.canvas.width, constrained.canvas.height], [3840, 2160]);
    notify(42, false);
    assert.deepEqual([constrained.canvas.width, constrained.canvas.height], [1280, 720]);
    notify(42, false);
    assert.deepEqual([constrained.canvas.width, constrained.canvas.height], [1280, 720]);

    // 原生大厅缩到普通 1080p 或换到超宽屏时按物理尺寸分配，退场继续沿用已有兼容预算。
    notify(0, true);
    constrained.viewport.width = 1280;
    constrained.viewport.height = 540;
    constrained.events.get("resize")();
    assert.deepEqual([constrained.canvas.width, constrained.canvas.height], [2560, 1080]);
    constrained.events.get("revgame:pixel-budget")({ detail: 0 });
    notify(0, false);
    assert.ok(constrained.canvas.width < 2560);
});
