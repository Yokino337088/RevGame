// 复用真实 Pages 转换器，验证正式首页和测试入口继续共享同一套发布文件。
import assert from "node:assert/strict";
import { createHash } from "node:crypto";
import { spawnSync } from "node:child_process";
import { mkdtempSync, mkdirSync, readFileSync, readdirSync, rmSync, writeFileSync } from "node:fs";
import { tmpdir } from "node:os";
import { join } from "node:path";
import { fileURLToPath } from "node:url";
import test from "node:test";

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
