// CI 使用隔离的内存凭据和计数器。没有外网请求，也不消耗正式玩家的月度额度。
import assert from "node:assert/strict";
import { createHash, generateKeyPairSync, sign } from "node:crypto";
import { readFileSync } from "node:fs";
import test from "node:test";
import { permittedFiles } from "./manifest.mjs";
import { PagesBudget } from "./worker.mjs";

// 覆盖真实的 Web Crypto 验签逻辑。Worker 生产密钥仍由源码常量锁定。
const pair = generateKeyPairSync("rsa", { modulusLength: 2048, publicExponent: 65537 });
const modulus = Buffer.from(pair.publicKey.export({ format: "jwk" }).n, "base64url").toString("base64");
const core = { sha256: "a".repeat(64), size: 2400, groups: ["Core"] };
const other = { sha256: "b".repeat(64), size: 4800, groups: ["Endless"] };
const grant = { schema: 2, platform: "PC", purpose: "download", resourceVersion: "c".repeat(64), files: [core, other] };

// 每个样本按原始 JSON 字节做独立签名，错误分支可以只改一种输入。
function issue(document)
{
    const bytes = Buffer.from(JSON.stringify(document));
    const version = createHash("sha256").update(bytes).digest("hex");
    const signed = Buffer.from(sign("sha256", bytes, pair.privateKey).toString("base64"));
    return { bytes, version, signed };
}

// 只验证本次输入。客户端发来的版本名与目录里面声明的 resourceVersion 是两条独立摘要。
function read(document)
{
    const { bytes, version, signed } = issue(document);
    return permittedFiles(bytes, version, document.platform, () => signed, modulus);
}

test("签名钥与产物一致，V2 核心及可选对象可同时申请，旧清单保留可选范围", async () =>
{
    const source = readFileSync(new URL("./worker.mjs", import.meta.url), "utf8");
    const expected = readFileSync(new URL("../../UnityCI/asset_public_key.txt", import.meta.url), "ascii").trim();
    assert.equal(source.match(/const assetModulus = "([^"]+)";/)[1], expected);
    for (const platform of ["Android", "PC"])
    {
        assert.deepEqual(await read({ ...grant, platform }), new Map([[core.sha256, 2400], [other.sha256, 4800]]));
        const legacy = { schema: 1, platform, files: [{ ...core, groups: [] }, core, other] };
        assert.deepEqual(await read(legacy), new Map([[other.sha256, 4800]]));
    }
});

test("错误平台、篡改、错签名、安装目录冒充许可、重复声明与超限一律拒绝", async () =>
{
    const { bytes, version, signed } = issue(grant);
    await assert.rejects(permittedFiles(bytes, version, "Android", () => signed, modulus));
    await assert.rejects(permittedFiles(bytes, "0".repeat(64), "PC", () => signed, modulus));
    const bad = issue({ ...grant, resourceVersion: "d".repeat(64) });
    await assert.rejects(permittedFiles(bad.bytes, bad.version, "PC", () => signed, modulus));
    for (const invalid of [{ ...grant, purpose: "install" }, { ...grant, map: "RVMP" },
        { ...grant, files: [core, core] }, { ...grant, files: [{ ...core, groups: [] }] },
        { ...grant, files: [{ ...other, size: 104857601 }] }, { ...grant, schema: 3 }])
    {
        await assert.rejects(read(invalid));
    }
});

test("核心下载和旧版共享额度及续传规则，目录失败不得预扣或暴露真实地址", async () =>
{
    let used = 0;
    const budget = new PagesBudget({ storage: { sql: {
        exec(sql, amount)
        {
            if (sql.startsWith("UPDATE"))
            {
                used += amount;
            }
            return { one: () => ({ used }) };
        }
    } } });
    const { bytes, version, signed } = issue(grant);
    const revision = "f".repeat(40);
    const url = "https://internal/lite/" + version + "/" + revision + "/PC/bundles/" + core.sha256 + ".ab";
    // 先给生产验证器一份测试密钥的签名，必须拒绝，再注入独立验签成功的许可模拟测试部署。
    budget.catalogBytes = async path => path.endsWith(".sig") ? signed : bytes;
    const denied = await budget.fetch(new Request(url));
    assert.equal(denied.status, 410);
    assert.equal(denied.headers.get("Location"), null);
    assert.equal(used, 0);
    budget.nativeFiles = () => read(grant);
    const headers = { "X-Rev-Source": "isolated" };
    const start = await budget.fetch(new Request(url, { headers }));
    assert.equal(start.status, 307);
    assert.equal(start.headers.get("Location"), "https://raw.githubusercontent.com/Yokino337088/RevGame/" +
        revision + "/PC/bundles/" + core.sha256 + ".ab");
    assert.equal(used, core.size);
    const resume = await budget.fetch(new Request(url, { headers: { ...headers, Range: "bytes=900-" } }));
    assert.equal(resume.status, 307);
    assert.equal(used, core.size);
    used = 69999999999;
    const exceeded = await budget.fetch(new Request(url, { headers: { "X-Rev-Source": "different" } }));
    assert.equal(exceeded.status, 401);
    assert.equal(exceeded.headers.get("Location"), null);
});
