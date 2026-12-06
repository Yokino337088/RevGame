// 这些函数按值注入选中的文档。它们不能读取扩展权限、配对码或 Service Worker 状态。

/** 回读顶层文档身份。调用方同时用浏览器返回的 documentId 固定后续操作。 */
export function pageIdentity() {
    return { url: location.href, title: document.title };
}

/** 实测页面 CSS 像素范围。WebGL 的画布矩形用于把游戏坐标换算为浏览器输入坐标。 */
export function pageViewport() {
    const rect = document.querySelector("canvas[data-rev-automation]")?.getBoundingClientRect();
    return {
        width: innerWidth, height: innerHeight, devicePixelRatio, visibility: document.visibilityState,
        scrollX, scrollY,
        canvas: rect ? { x: rect.x, y: rect.y, width: rect.width, height: rect.height } : null
    };
}

/** 读取页面公开给当前浏览器的内容。媒体只记录普通链接或播放状态。 */
export function capturePage(limit) {
    /** 将可导出的链接限制为普通网页地址。 */
    function httpUrl(value) {
        if (!value || value.length > 4096) {
            return null;
        }
        try {
            const url = new URL(value, document.baseURI);
            return ["https:", "http:"].includes(url.protocol) && !url.username && !url.password ? url.href : null;
        } catch {
            return null;
        }
    }

    /** 将页面文案收成单行，限制超长页面的数据量。 */
    function text(value, maximum = 300) {
        return value?.replace(/\s+/g, " ").trim().slice(0, maximum) ?? "";
    }

    /** 识别浏览器资源记录中可作为媒体入口的文件。 */
    function mediaKind(value) {
        const path = new URL(value).pathname.toLowerCase();
        if (/\.(m3u8|mpd)$/.test(path)) {
            return "manifest";
        }
        return /\.(mp4|m4v|webm|ogv|mov|mp3|m4a|opus|ogg|wav)$/.test(path) ? "file" : null;
    }

    const media = new Map();
    /** 合并 DOM 和 Resource Timing 命中的同一链接，保留直链或清单类型。 */
    function addMedia(value, source, fallback, details = {}) {
        const url = httpUrl(value);
        if (!url || media.size >= limit && !media.has(url)) {
            return;
        }
        media.set(url, { url, source, kind: mediaKind(url) ?? fallback, ...media.get(url), ...details });
    }

    // 媒体可以在页面中静态声明，也可以由播放器选择或通过网络请求提交给它。
    const players = [];
    for (const node of Array.from(document.querySelectorAll("video,audio")).slice(0, limit)) {
        const source = node.currentSrc || node.getAttribute("src");
        const encrypted = Boolean(node.mediaKeys);
        players.push({
            type: node.localName,
            url: httpUrl(source),
            delivery: encrypted ? "encrypted" : source?.startsWith("blob:") ? "blob" : source ? "url" : "unknown",
            playing: !node.paused && !node.ended,
            seconds: Number.isFinite(node.duration) ? node.duration : null,
            width: node.videoWidth ?? null,
            height: node.videoHeight ?? null,
            poster: httpUrl(node.getAttribute("poster"))
        });
        if (!encrypted) {
            addMedia(source, node.localName, "source");
            for (const item of Array.from(node.querySelectorAll("source[src]")).slice(0, limit)) {
                const mime = text(item.type);
                addMedia(item.getAttribute("src"), "source", "source", { mime });
            }
        }
    }

    const resources = [];
    for (const entry of performance.getEntriesByType("resource").slice(-Math.max(limit, 100))) {
        const url = httpUrl(entry.name);
        if (!url) {
            continue;
        }
        const kind = mediaKind(url);
        if (kind || ["video", "audio"].includes(entry.initiatorType)) {
            addMedia(url, "resource", kind ?? "source");
        }
        if (resources.length < limit) {
            resources.push({
                url, type: entry.initiatorType, durationMs: Number(entry.duration.toFixed(2)),
                transferBytes: entry.transferSize || null
            });
        }
    }

    const links = [];
    for (const item of Array.from(document.querySelectorAll("a[href]")).slice(0, limit * 3)) {
        const url = httpUrl(item.getAttribute("href"));
        if (!url) {
            continue;
        }
        if (links.length < limit) {
            links.push({ text: text(item.innerText), url });
        }
        if (mediaKind(url)) {
            addMedia(url, "link", "source");
        }
    }

    const meta = {};
    for (const name of ["description", "og:title", "og:description", "og:image", "og:video", "og:video:url", "og:video:secure_url"]) {
        const content = document.querySelector(`meta[name="${name}"],meta[property="${name}"]`)?.content;
        if (content) {
            meta[name] = text(content, 1200);
            if (name.startsWith("og:video")) {
                addMedia(content, name, "source");
            }
        }
    }
    const navigation = performance.getEntriesByType("navigation")[0];
    return {
        url: httpUrl(location.href),
        title: text(document.title),
        capturedAt: new Date().toISOString(),
        language: document.documentElement.lang,
        visibility: document.visibilityState,
        canonical: httpUrl(document.querySelector('link[rel="canonical"]')?.getAttribute("href")),
        meta,
        headings: Array.from(document.querySelectorAll("h1,h2,h3")).slice(0, limit)
            .map(node => ({ level: Number(node.localName[1]), text: text(node.innerText) })),
        text: text(document.body?.innerText, 12000),
        selection: text(window.getSelection()?.toString(), 8000),
        links, players, media: [...media.values()], resources,
        navigationMs: navigation ? {
            responseStart: navigation.responseStart, domContentLoaded: navigation.domContentLoadedEventEnd,
            load: navigation.loadEventEnd
        } : null
    };
}

/** 在页面本身的隔离目标画布上调用 Revolution 已有接口，返回真实注册表和执行回执。 */
export async function callPage(action, payload, confirm) {
    try {
        const canvases = Array.from(document.querySelectorAll("canvas")).filter(canvas => canvas.revAutomation);
        if (canvases.length > 1) {
            throw new Error("此文档有多个 Revolution 画布，请使用单实例测试页。");
        }
        const api = canvases[0]?.revAutomation;
        if (action === "runtime.capabilities") {
            if (!api) {
                return { success: true, data: { actions: [], commands: [], gmEnabled: false, edgeFrames: false } };
            }
            const reply = await api.request(action, payload, confirm);
            if (reply.success) {
                reply.data.edgeFrames = Boolean(api.frames);
            }
            return reply;
        }
        if (!api) {
            throw new Error("此页的 Revolution 测试桥未就绪，请打开 WebGL 测试入口并等游戏加载。");
        }
        if (action === "web.frames.start") {
            if (document.hidden) {
                throw new Error("请把已绑定的 Edge 标签页切到前台，再开始测帧。");
            }
            return { success: true, data: api.frames.start(payload.capacity, payload.countTextures === true) };
        }
        if (action === "web.frames.stop") {
            return { success: true, data: api.frames.stop() };
        }
        if (action === "web.frames.cancel") {
            return { success: true, data: { cancelled: api.frames.cancel() } };
        }
        return await api.request(action, payload, confirm);
    } catch (error) {
        return { success: false, error: "EdgePageError", message: String(error.message ?? error).slice(0, 2000) };
    }
}

/** 取消当前页内等待；解绑时同时卸下仍在使用的帧采样钩子。 */
export function cancelPage(includeFrames) {
    const canvases = Array.from(document.querySelectorAll("canvas")).filter(canvas => canvas.revAutomation);
    if (canvases.length === 1) {
        canvases[0].revAutomation.cancel();
        if (includeFrames) {
            canvases[0].revAutomation.frames?.cancel();
        }
    }
}
