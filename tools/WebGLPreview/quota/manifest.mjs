// 发布端把许可的 SHA-256 放入签名资源目录。这里再次验签，客户端不能自行提交文件大小或 URL。
const sha = /^[a-f0-9]{64}$/;
const group = /^[A-Za-z][A-Za-z0-9_-]{0,63}$/;
const utf8 = new TextDecoder("utf-8", { fatal: true });

// RSA 模数在构建仓库中使用 Base64，Web Crypto 的 JWK 字段需要无填充的 Base64URL。
function publicKey(modulus)
{
    const n = modulus.replace(/\+/g, "-").replace(/\//g, "_").replace(/=+$/, "");
    return crypto.subtle.importKey("jwk", { kty: "RSA", n, e: "AQAB", alg: "RS256", ext: true },
        { name: "RSASSA-PKCS1-v1_5", hash: "SHA-256" }, false, ["verify"]);
}

// 密钥只能由 Worker 的部署代码提供。下载方提交的 URL 仅包含平台、固定提交和内容摘要。
export async function permittedFiles(bytes, version, platform, proof, modulus)
{
    if (bytes.byteLength === 0 || bytes.byteLength > 1048576 || !["PC", "Android"].includes(platform))
    {
        throw new Error("catalog-size");
    }
    const digest = new Uint8Array(await crypto.subtle.digest("SHA-256", bytes));
    if (Array.from(digest, b => b.toString(16).padStart(2, "0")).join("") !== version)
    {
        throw new Error("catalog-digest");
    }
    const plan = JSON.parse(utf8.decode(bytes));
    if (plan.platform !== platform || !Array.isArray(plan.files) || plan.files.length === 0 || plan.files.length > 4096)
    {
        throw new Error("catalog-platform");
    }
    const grant = plan.schema === 2;
    if (grant)
    {
        // 只接收专用许可。即使安装清单也有合法签名，仍不得用它申请内置包。
        if (plan.purpose !== "download" || typeof plan.resourceVersion !== "string" || !sha.test(plan.resourceVersion) ||
            Object.keys(plan).sort().join() !== "files,platform,purpose,resourceVersion,schema")
        {
            throw new Error("catalog-purpose");
        }
        const signature = Uint8Array.from(atob(utf8.decode(await proof())), c => c.charCodeAt(0));
        if (!(await crypto.subtle.verify("RSASSA-PKCS1-v1_5", await publicKey(modulus), signature, bytes)))
        {
            throw new Error("catalog-signature");
        }
    }
    else if (plan.schema !== 1)
    {
        throw new Error("catalog-schema");
    }

    const result = new Map();
    let previous = "";
    for (const item of plan.files)
    {
        if (!Array.isArray(item.groups) || !item.groups.every(g => typeof g === "string" && group.test(g)) ||
            typeof item.sha256 !== "string" || !sha.test(item.sha256) || !Number.isSafeInteger(item.size) ||
            item.size <= 0 || item.size > 104857600)
        {
            throw new Error("catalog-file");
        }
        if (!grant)
        {
            // 旧客户端只认已有可选组。Core 是 V2 许可里的保留标志，不能让无签名的 V1 路径扩权。
            if (item.groups.length === 0 || item.groups.includes("Core"))
            {
                continue;
            }
        }
        else if (item.sha256 <= previous || item.groups.length === 0 || item.groups.length > 65 ||
            item.groups.some((name, index) => index > 0 && item.groups[index - 1] >= name) ||
            Object.keys(item).sort().join() !== "groups,sha256,size")
        {
            throw new Error("catalog-entry");
        }
        previous = item.sha256;
        result.set(item.sha256, item.size);
    }
    return result;
}
