// 复用真实 Pages 转换器，验证正式首页和测试入口继续共享同一套发布文件。
import assert from "node:assert/strict";
import { createHash } from "node:crypto";
import { spawnSync } from "node:child_process";
import { mkdtempSync, mkdirSync, readFileSync, readdirSync, rmSync, writeFileSync } from "node:fs";
import { tmpdir } from "node:os";
import { join } from "node:path";
import { fileURLToPath } from "node:url";
import test from "node:test";
import vm from "node:vm";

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
</script>`);
    return { source, site: join(root, "site") };
}

test("同一份正式构建生成独立测试页，两个入口使用相同文件和版本", context => {
    const { source, site } = setup(context);
    const converter = fileURLToPath(new URL("./prepare-github-pages.mjs", import.meta.url));
    const reply = spawnSync(process.execPath, [converter, source, site], { encoding: "utf8" });
    assert.equal(reply.status, 0, reply.stderr);
    const player = readFileSync(join(site, "index.html"), "utf8");
    const testPage = readFileSync(join(site, "automation", "index.html"), "utf8");
    assert.match(player, /content="available"/);
    assert.doesNotMatch(player, /<base href=/);
    assert.equal(testPage, player.replace('content="available">', 'content="isolated">')
        .replace("<head>", '<head><base href="../">\n  '));
    assert.deepEqual(readdirSync(join(site, "automation")), ["index.html"]);
});

test("正式根地址按桌面物理分辨率绘制，获准的测试启动把 Unity 存档留在内存", () => {
    const template = readFileSync(new URL(
        "../../RevGame_Client/UnityProject/RevGame.Unity/Assets/WebGLTemplates/RevGameFullscreen/index.html", import.meta.url), "utf8");
    const script = template.match(/<script>([\s\S]+)<\/script>/)[1]
        .replace(/#if\b[^\n]*\n[\s\S]*?#endif[^\n]*\n/g, "")
        .replace(/\{\{\{ JSON\.stringify\(\w+\) \}\}\}/g, '"RevGame"')
        .replace(/\{\{\{ [A-Z_]+ \}\}\}/g, "fixture.js");
    /** 模拟高 DPI 桌面上的真实加载器回调，观察初始画布和传给 Unity 的启动参数。 */
    function startup(testRequested, marker = "available") {
        const url = new URL("https://yokino337088.github.io/RevGame/");
        const canvas = { getBoundingClientRect: () => ({ width: 1920, height: 1080 }), addEventListener() {},
            setAttribute(key, value) { this[key] = value; } };
        const element = { addEventListener() {} };
        let loader;
        let configuration;
        const context = {
            URL, location: url, devicePixelRatio: 2,
            matchMedia: query => ({ matches: query === "(resolution: 2dppx)", addEventListener() {} }),
            revGameAutomationStart: testRequested, addEventListener() {},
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
        return { configuration, canvas };
    }
    const ordinary = startup(false);
    assert.equal(ordinary.canvas.width, 3840);
    assert.equal(ordinary.canvas.height, 2160);
    assert.equal(ordinary.configuration.arguments, undefined);
    assert.equal(ordinary.configuration.unityFileSystemInit, undefined);
    const isolated = startup(true);
    assert.deepEqual(Array.from(isolated.configuration.arguments), ["-revTestSession"]);
    assert.equal(isolated.canvas["data-rev-automation"], "enabled");
    assert.equal(typeof isolated.configuration.unityFileSystemInit, "function");
    assert.equal(startup(false, "isolated").canvas["data-rev-automation"], "enabled");
});
