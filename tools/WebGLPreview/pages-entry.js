// 由发布器在加载 Unity 前调用。回环预览不占用玩家的月度额度。
async function startPages(loader, endpoint, version, files)
{
    if (location.origin !== "https://yokino337088.github.io")
    {
        document.body.append(loader);
        return;
    }
    const panel = document.querySelector("#status .panel");
    const status = panel.parentElement;
    let blocked = false;

    // 沿用现有加载面板，不触碰存档，也不自动跳转或触发安装。
    function stop(code)
    {
        blocked = true;
        status.hidden = false;
        panel.innerHTML = "<h1>围棋大作战</h1><p></p><a style='color:#ffebae' href='https://github.com/Yokino337088/RevGame/releases'>下载完整客户端</a>";
        panel.querySelector("p").textContent = code === 429 ?
            "本月网页试玩额度已用完，下月恢复。你可以下载完整版继续游玩。" :
            "暂时无法加载网页试玩。请稍后刷新，或下载完整版。";
    }

    // 只在已激活的控制器返回相同清单版本后允许加载，避免升级时混用旧包。
    async function ready()
    {
        const sw = navigator.serviceWorker;
        const registration = await sw.register(new URL("rev-cache.js", document.baseURI), { updateViaCache: "none" });
        await sw.ready;
        for (let attempt = 0; attempt < 60; attempt++)
        {
            if (sw.controller && sw.controller === registration.active)
            {
                const channel = new MessageChannel();
                const answer = new Promise(resolve =>
                {
                    channel.port1.onmessage = event => resolve(event.data);
                    setTimeout(() => resolve(null), 400);
                });
                sw.controller.postMessage("rev-version", [channel.port2]);
                const current = await answer;
                channel.port1.close();
                if (current === version)
                {
                    return;
                }
            }
            await new Promise(resolve => setTimeout(resolve, 150));
        }
        throw new Error("资源版本尚未同步");
    }

    // 主动缓存只按顺序下载尚未缓存的 AB，防止并发占满内存和网络。
    async function cacheAll(button)
    {
        button.disabled = true;
        const bundles = files.filter(file => file.path.startsWith("StreamingAssets/"));
        const cache = await caches.open("RevGame.Pages.Content.v1");
        let done = 0;
        for (const file of bundles)
        {
            if (blocked)
            {
                return;
            }
            const key = new URL("__rev_cache__/" + file.sha, document.baseURI);
            if (!(await cache.match(key)))
            {
                const response = await fetch(new URL(file.path, document.baseURI));
                // 读完当前包才进入下一项，避免取消共享的预载响应。
                await response.arrayBuffer();
                if (!response.ok || !(await cache.match(key)))
                {
                    throw new Error("缓存未完成");
                }
            }
            button.textContent = "已缓存 " + (++done) + " / " + bundles.length;
        }
    }

    try
    {
        // 额度耗尽时不注册新控制器，不请求 Loader、Wasm 或首屏包。
        let check;
        for (let attempt = 0; attempt < 3; attempt++)
        {
            check = await fetch(endpoint + "/status", { cache: "no-store", signal: AbortSignal.timeout(10000) });
            const delay = Number(check.headers.get("Retry-After"));
            if (check.status !== 503 || !(delay > 0) || attempt === 2)
            {
                break;
            }
            await new Promise(resolve => setTimeout(resolve, Math.min(delay, 10) * 1000));
        }
        if (!check.ok || !(await check.json()).allowed)
        {
            return stop(check.status);
        }
        navigator.serviceWorker.addEventListener("message", event =>
        {
            if (event.data?.type === "rev-denied")
            {
                stop(event.data.status);
            }
        });
        await Promise.race([ready(), new Promise((_, reject) => setTimeout(reject, 20000))]);
        // 正常启动无需点击。主动缓存入口放在加载进度下方。
        const button = document.createElement("button");
        const total = files.filter(file => file.path.startsWith("StreamingAssets/"))
            .reduce((sum, file) => sum + file.size, 0);
        button.textContent = "缓存全部资源包（最多 " + Math.ceil(total / 1000000) + " MB）";
        button.onclick = () => cacheAll(button).catch(() =>
        {
            button.textContent = "缓存未完成，点击重试";
            button.disabled = false;
        });
        panel.append(button);
        document.body.append(loader);
    }
    catch
    {
        stop(503);
    }
}
