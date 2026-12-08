// 这些函数按值注入选中的文档。它们不能读取扩展权限、配对码或 Service Worker 状态。

/** 回读顶层文档身份。调用方同时用浏览器返回的 documentId 固定后续操作。 */
export function pageIdentity() {
    return {
        url: location.href, title: document.title, visibility: document.visibilityState,
        readyState: document.readyState,
        revGame: document.querySelector('meta[name="revgame-automation"]')?.content ?? null
    };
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

/** 为正在后台跑功能用例的一个 Unity 实例续租。历史 WebGL 构建仍可使用同步状态查询。 */
export function pageBackground(seconds) {
    const canvases = [...document.querySelectorAll("canvas")].filter(canvas => canvas.revAutomation);
    if (canvases.length === 1) {
        const canvas = canvases[0];
        if (typeof canvas.revAutomation.background === "function") {
            canvas.revGameLegacyBackground?.(0);
            return { supported: true, ...canvas.revAutomation.background(seconds) };
        }
        if (typeof canvas.revGameLegacyBackground === "function") {
            return canvas.revGameLegacyBackground(seconds);
        }
    }
    return { supported: false, active: false, visibility: document.visibilityState };
}

/** 以结构化方式读取指定控件和视口。文本输入值留在页面里，回执提供类型、选中和禁用状态。 */
export function domSnapshot(selector, limit = 40) {
    const query = selector ?? "a[href],button,input,select,textarea,summary,[role=button],[role=link],[contenteditable=true]";
    const matches = document.querySelectorAll(query);
    const active = document.activeElement;
    const elements = Array.from(matches).slice(0, limit).map((node, index) => {
        const rect = node.getBoundingClientRect();
        const tag = node.localName;
        const label = node.getAttribute("aria-label") || node.getAttribute("placeholder")
            || (node.matches("input,textarea,[contenteditable]") ? "" : node.innerText) || "";
        return {
            index, tag, id: node.id || null, role: node.getAttribute("role"), type: node.getAttribute("type"),
            label: label.replace(/\s+/g, " ").trim().slice(0, 200),
            disabled: node.matches(":disabled") || node.getAttribute("aria-disabled") === "true",
            focused: node === active, visible: !!(rect.width && rect.height && node.getClientRects().length),
            checked: tag === "input" && ["checkbox", "radio"].includes(node.type) ? node.checked : null,
            selectedIndex: tag === "select" ? node.selectedIndex : null,
            rect: { x: rect.x, y: rect.y, width: rect.width, height: rect.height }
        };
    });
    return {
        url: location.href, title: document.title, visibility: document.visibilityState, readyState: document.readyState,
        viewport: { width: innerWidth, height: innerHeight, scrollX, scrollY },
        matched: matches.length, truncated: matches.length > elements.length, elements
    };
}

/** 在已确定文档中执行限定的 DOM 操作。游戏画布继续用 web.input 发送原生输入。 */
export function actOnElement(args) {
    const matches = document.querySelectorAll(args.selector);
    if (!matches.length || (args.index === undefined && matches.length !== 1) || !matches[args.index ?? 0]) {
        throw new Error("找不到唯一控件，请先用 web.dom.snapshot 读取匹配项和当前索引。");
    }
    const node = matches[args.index ?? 0];
    if (node.matches(":disabled") || node.getAttribute("aria-disabled") === "true") {
        throw new Error("目标控件已禁用。");
    }
    if (node.matches("input[type=password],input[type=file],input[type=hidden]")) {
        throw new Error("此类输入由页面自己的专用流程处理。");
    }
    /** 同时通知使用原生输入事件监听更新的页面。 */
    const changed = () => {
        node.dispatchEvent(new Event("input", { bubbles: true }));
        node.dispatchEvent(new Event("change", { bubbles: true }));
    };
    switch (args.operation) {
        case "click":
            node.click();
            break;
        case "focus":
            node.focus({ preventScroll: true });
            if (document.activeElement !== node) {
                throw new Error("目标控件没有接收文档内焦点。");
            }
            break;
        case "scroll":
            node.scrollIntoView({ block: "center", inline: "nearest", behavior: "instant" });
            break;
        case "fill":
            if (typeof args.text !== "string" || !node.matches("input,textarea,[contenteditable=true]")
                    || node.readOnly || node.matches("input[type=button],input[type=submit],input[type=checkbox],input[type=radio]")) {
                throw new Error("填写需要可编辑的文本控件和 text。");
            }
            if (node.isContentEditable) {
                node.textContent = args.text;
            } else {
                node.value = args.text;
            }
            changed();
            break;
        case "select":
            if (node.localName !== "select" || ![...node.options].some(option => option.value === args.text && !option.disabled)) {
                throw new Error("没有可选的对应值。text 应为选项的 value。");
            }
            node.value = args.text;
            changed();
            break;
        case "check":
            if (!node.matches("input[type=checkbox]") || typeof args.checked !== "boolean") {
                throw new Error("勾选需要复选框和 checked。");
            }
            if (node.checked !== args.checked) {
                node.click();
            }
            if (node.checked !== args.checked) {
                throw new Error("页面取消了复选框的状态变化。");
            }
            break;
        default:
            throw new Error("未知的 DOM 操作。");
    }
    return { applied: true, matched: matches.length, visibility: document.visibilityState };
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
            throw new Error("此页的 Revolution 测试桥未就绪。请使用 web.tab.bind 等待测试会话。");
        }
        if (action === "web.frames.start") {
            if (document.hidden) {
                throw new Error("该采样需要实际可见的绘制窗口；后台验证可读取业务快照。");
            }
            return { success: true, data: api.frames.start(payload.capacity, payload.countTextures === true, payload.measureGpu === true) };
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
