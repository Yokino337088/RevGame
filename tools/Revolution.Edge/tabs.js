// 只管理配对时的 Edge 窗口里由测试创建或由用户加入的标签页。

/** 解析普通网页地址。浏览器内部页、文件协议和嵌入密码的地址不进入导航接口。 */
export function webUrl(value) {
    if (typeof value !== "string" || value.length > 4096 || /[\u0000-\u0020\u007f]/.test(value)) {
        throw new Error("请提供完整的 HTTP 或 HTTPS 网页地址。");
    }
    const url = new URL(value);
    if (!["http:", "https:"].includes(url.protocol) || url.username || url.password) {
        throw new Error("网页地址必须使用 HTTP 或 HTTPS，且不含用户名和密码。");
    }
    return url;
}

/** 生成当前网站的浏览器权限匹配式。应用层仍按精确 origin 校验端口。 */
export function originPattern(url) {
    return `${url.protocol}//${url.hostname}/*`;
}

/** 浏览器动作由 worker 的标签页接口执行，公开网页脚本不能提供这些动作。 */
export function isTabAction(name) {
    return name.startsWith("web.tab.") || name.startsWith("web.tabs.") || name === "web.extension.reload";
}

/** 只返回当前会话登记的标签，指定未知的 ID 会拒绝执行。 */
function enrolled(state, id) {
    const item = state.tabs[id];
    if (!item) {
        throw new Error("该标签页尚未加入当前浏览器会话。");
    }
    return item;
}

/** 这些字段来自 Edge 当前的标签状态，URL 缺少站点授权时返回 null。 */
function view(state, tab) {
    return {
        tabId: tab.id, windowId: tab.windowId, index: tab.index,
        url: tab.url || null, pendingUrl: tab.pendingUrl || null, title: tab.title || null,
        status: tab.status ?? "unknown", active: tab.active, pinned: tab.pinned, muted: tab.mutedInfo?.muted ?? false,
        groupId: tab.groupId ?? -1, createdByTest: state.tabs[tab.id]?.created === true,
        discarded: tab.discarded ?? false, autoDiscardable: tab.autoDiscardable ?? null,
        bound: state.target?.tabId === tab.id
    };
}

/** 记录本轮创建的标签及其真实浏览器窗口，以便后续操作或 finally 清理。 */
async function remember(state, tab, save) {
    state.tabs[tab.id] = { created: true };
    if (!state.windows.includes(tab.windowId)) {
        state.windows.push(tab.windowId);
    }
    await save();
    return view(state, tab);
}

/** 校验窗口归属。整个 Edge 配置里其余窗口仍可由用户正常使用。 */
function windowIdFor(state, id) {
    const windowId = id ?? state.windowId;
    if (!state.windows.includes(windowId)) {
        throw new Error("该窗口尚未加入当前浏览器会话。");
    }
    return windowId;
}

/** 捕捉 Chrome 接受导航后的首个加载或网址事件，避免把正在离开的文档当成新页。 */
async function navigate(tabId, args, release, signal) {
    const destination = args.mode === "url" ? webUrl(args.url).href : null;
    const previous = await chrome.tabs.get(tabId);
    if (destination && previous.url === destination && !previous.pendingUrl && previous.status === "complete") {
        // 相同地址已完成加载。需要重新请求同一页时显式用 reload。
        return false;
    }
    let seen;
    let timer;
    const observed = new Promise(resolve => { seen = resolve; });
    /** 只接收本标签的真正导航事件。静音、缩放或标题变化都不会确认导航。 */
    const updated = (id, info) => {
        if (id === tabId && (info.url !== undefined || info.status === "loading" || info.status === "complete")) {
            seen(true);
        }
    };
    /** 取消时结束等待。已交给 Edge 的导航仍按浏览器自己的生命周期收尾。 */
    const aborted = () => seen(false);
    chrome.tabs.onUpdated.addListener(updated);
    signal?.addEventListener("abort", aborted, { once: true });
    try {
        signal?.throwIfAborted();
        switch (args.mode) {
            case "url":
                await chrome.tabs.update(tabId, { url: destination });
                break;
            case "reload":
                await chrome.tabs.reload(tabId, { bypassCache: args.bypassCache === true });
                break;
            case "back":
                await chrome.tabs.goBack(tabId);
                break;
            case "forward":
                await chrome.tabs.goForward(tabId);
                break;
            default:
                throw new Error("未知的网页导航方式。");
        }
        await release(tabId);
        const current = await chrome.tabs.get(tabId);
        if (current.pendingUrl || current.status === "loading" || current.url !== previous.url) {
            seen(true);
        }
        timer = setTimeout(() => seen(false), 1500);
        const started = await observed;
        signal?.throwIfAborted();
        if (!started) {
            throw new Error("Edge 暂未报告导航开始，请查询标签状态后再绑定页面。");
        }
        return true;
    } finally {
        clearTimeout(timer);
        chrome.tabs.onUpdated.removeListener(updated);
        signal?.removeEventListener("abort", aborted);
    }
}

/** 对会话中登记的网页执行一笔浏览器操作。worker 串行保存登记和页面绑定。 */
export async function runTabAction(name, args, confirm, { state, save, release, bind, signal }) {
    if (name === "web.tabs.list") {
        const allTabs = await chrome.tabs.query(args.windowId === undefined ? {} : { windowId: args.windowId });
        const granted = new Set((await Promise.all(Object.keys(state.sites ?? {}).map(async origin =>
            await chrome.permissions.contains({ origins: [originPattern(webUrl(origin))] }) ? origin : null))).filter(Boolean));
        /** 已批准站点的网页出现在候选列表，不因此获得关闭、移动或导航许可。 */
        const visible = tab => {
            if (state.tabs[tab.id]) {
                return !state.tabs[tab.id].closed;
            }
            if (!tab.url) {
                return false;
            }
            const url = new URL(tab.url);
            return granted.has(url.origin);
        };
        return {
            tabs: allTabs.filter(visible).map(tab => view(state, tab)),
            boundTabId: state.target?.tabId ?? null,
            windowId: state.windowId ?? null
        };
    }
    if (name === "web.tab.bind") {
        return bind(args);
    }
    if (name === "web.tab.open") {
        const url = webUrl(args.url).href;
        const active = args.active ?? !args.bind;
        /** 接单时登记真实浏览器标签。自动绑定失败可以回收本步自己创建的页面。 */
        async function opened(tab) {
            const result = await remember(state, tab, save);
            if (!args.bind) {
                return result;
            }
            try {
                return { ...result, ...(await bind({ tabId: tab.id, waitFor: args.waitFor, timeoutMs: args.timeoutMs })), bound: true };
            } catch (error) {
                await chrome.tabs.remove(tab.id).catch(() => {});
                state.tabs[tab.id].closed = true;
                await save();
                throw error;
            }
        }
        if (args.newWindow) {
            if (args.windowId !== undefined) {
                throw new Error("新窗口由 Edge 分配 ID，请省略 windowId。");
            }
            const window = await chrome.windows.create({ url, focused: active });
            const tab = window.tabs?.[0] ?? (await chrome.tabs.query({ windowId: window.id }))[0];
            if (!tab) {
                throw new Error("Edge 尚未返回新窗口中的标签页。");
            }
            return opened(tab);
        }
        if (state.windowId === undefined || state.windowId === null) {
            const window = await chrome.windows.getLastFocused({ windowTypes: ["normal"] });
            state.windowId = window.id;
            state.windows.push(window.id);
        }
        const tab = await chrome.tabs.create({ url, windowId: windowIdFor(state, args.windowId), active });
        return opened(tab);
    }
    if (name === "web.tabs.group") {
        const ids = [...new Set(args.tabIds)];
        const tabs = [];
        for (const id of ids) {
            enrolled(state, id);
            tabs.push(await chrome.tabs.get(id));
        }
        if (tabs.some(tab => tab.windowId !== tabs[0].windowId)) {
            throw new Error("请先把要分组的测试标签页移到同一个窗口。");
        }
        if (args.grouped === false) {
            await chrome.tabs.ungroup(ids);
            return { tabIds: ids, groupId: -1 };
        }
        const groupId = await chrome.tabs.group({ tabIds: ids, createProperties: { windowId: tabs[0].windowId } });
        return { tabIds: ids, groupId };
    }

    const { tabId } = args;
    const item = enrolled(state, tabId);
    if (item.closed) {
        if (name === "web.tab.close" || name === "web.tab.state") {
            return { tabId, closed: true };
        }
        throw new Error("该标签页已经关闭。");
    }
    if (name === "web.tab.close") {
        if (!item.created && !confirm) {
            throw new Error("关闭用户加入的已有标签页需要在本步明确确认。");
        }
        await release(tabId);
        await chrome.tabs.remove(tabId);
        item.closed = true;
        await save();
        return { tabId, closed: true };
    }
    if (name === "web.tab.navigate") {
        const navigationStarted = await navigate(tabId, args, release, signal);
        if (args.rebind) {
            return { ...(await bind({ tabId, waitFor: args.waitFor, timeoutMs: args.timeoutMs })), navigationStarted, bound: true };
        }
        return { ...view(state, await chrome.tabs.get(tabId)), navigationStarted };
    }
    if (name === "web.tab.duplicate") {
        return remember(state, await chrome.tabs.duplicate(tabId), save);
    }
    if (name === "web.tab.move") {
        const options = { index: args.index };
        if (args.windowId !== undefined) {
            options.windowId = windowIdFor(state, args.windowId);
        }
        await chrome.tabs.move(tabId, options);
    } else if (name === "web.tab.activate") {
        const tab = await chrome.tabs.update(tabId, { active: true });
        if (args.focusWindow) {
            await chrome.windows.update(tab.windowId, { focused: true });
        }
    } else if (name === "web.tab.configure") {
        const settings = {};
        if (args.pinned !== undefined) {
            settings.pinned = args.pinned;
        }
        if (args.muted !== undefined) {
            settings.muted = args.muted;
        }
        if (Object.keys(settings).length) {
            await chrome.tabs.update(tabId, settings);
        }
        if (args.zoom !== undefined) {
            // Edge 默认按网站共享缩放。测试只改该标签，避免影响同站的其他页面。
            await chrome.tabs.setZoomSettings(tabId, { mode: "automatic", scope: "per-tab" });
            await chrome.tabs.setZoom(tabId, args.zoom);
        }
    } else if (name !== "web.tab.state") {
        throw new Error("未知的 Edge 标签页动作。");
    }
    return { ...view(state, await chrome.tabs.get(tabId)), zoom: await chrome.tabs.getZoom(tabId) };
}
