// 这个适配只用于用户已经授权的 RevGame Pages 网站。它不会在普通网页中安装启动钩子。
const revGameOrigin = "https://yokino337088.github.io";

/** 检查正式试玩地址，测试别名和退出提示页仍走自己的启动逻辑。 */
export function isRevGameEntry(value) {
    const url = new URL(value);
    return url.origin === revGameOrigin && ["/RevGame/", "/RevGame/index.html"].includes(url.pathname)
        && !url.searchParams.has("exit");
}

/** 在这次导航的主文档开始执行。函数由值注入，所以不依赖模块里的变量。 */
function startRevGameTest() {
    const url = new URL(location.href);
    if (window !== window.top || url.origin !== "https://yokino337088.github.io"
            || !["/RevGame/", "/RevGame/index.html"].includes(url.pathname) || url.searchParams.has("exit")) {
        return;
    }

    // 新版模板读取这次导航的标志。标志在文档销毁时一起释放。
    window.revGameAutomationStart = true;

    /** 旧 Unity 生成文件没有后台续租接口。只给此隔离 Player 的隐藏帧安排慢速计时。 */
    function installLegacyCadence(canvas) {
        const request = window.requestAnimationFrame.bind(window);
        const cancel = window.cancelAnimationFrame.bind(window);
        const pending = new Map();
        let serial = 0;
        let until = 0;
        let expiry;
        const background = () => document.hidden && performance.now() < until;

        /** 一个 Unity 回调只从实际 rAF 或受浏览器约束的计时器其中之一执行。 */
        function schedule(id, item) {
            item.timer = background();
            const run = stamp => {
                pending.delete(id);
                item.callback(stamp);
            };
            item.handle = item.timer ? window.setTimeout(() => run(performance.now()), 100) : request(run);
        }

        /** 可见性改变时迁移待执行的 Unity 回调，其余页面回调交给原生 rAF。 */
        function reschedule() {
            for (const [id, item] of pending) {
                if (item.timer !== background()) {
                    (item.timer ? window.clearTimeout : cancel)(item.handle);
                    schedule(id, item);
                }
            }
        }

        window.requestAnimationFrame = callback => {
            if (callback?.name !== "Browser_mainLoop_runner") {
                return request(callback);
            }
            const id = --serial;
            const item = { callback };
            pending.set(id, item);
            schedule(id, item);
            return id;
        };
        window.cancelAnimationFrame = id => {
            const item = pending.get(id);
            if (item) {
                (item.timer ? window.clearTimeout : cancel)(item.handle);
                pending.delete(id);
            } else {
                cancel(id);
            }
        };
        document.addEventListener("visibilitychange", reschedule);
        Object.defineProperty(canvas, "revGameLegacyBackground", { value: seconds => {
            clearTimeout(expiry);
            const duration = Number.isFinite(seconds) ? Math.max(0, Math.min(60, seconds)) * 1000 : 0;
            until = performance.now() + duration;
            if (duration) {
                expiry = setTimeout(reschedule, duration);
            }
            reschedule();
            return { supported: true, legacy: true, active: background(), visibility: document.visibilityState };
        } });
        // 启动时标签可能已经隐藏。加载完成后由已认证的扩展在业务操作期间续租。
        canvas.revGameLegacyBackground(60);
    }

    // 旧版 Pages 在加载器 load 回调里创建 Unity。捕获阶段比它自己的回调更早，
    // 因此可以为这一个实例补上原有的隔离启动参数和画布标识。
    function configureLoader(event) {
        const script = event.target;
        if (script?.tagName !== "SCRIPT" || !script.src || typeof window.createUnityInstance !== "function") {
            return;
        }
        const source = new URL(script.src);
        const marker = document.querySelector('meta[name="revgame-automation"]')?.content;
        if (source.origin !== url.origin || !/^\/RevGame\/Build\/[A-Za-z0-9._-]+\.loader\.js$/.test(source.pathname)
                || marker !== "available") {
            return;
        }

        window.removeEventListener("load", configureLoader, true);
        const create = window.createUnityInstance;
        window.createUnityInstance = function (canvas, config, onProgress) {
            window.createUnityInstance = create;
            if (canvas?.id === "unity-canvas" && config) {
                config.arguments = [...new Set([...(config.arguments ?? []), "-revTestSession"])];
                // Unity 默认挂载 IndexedDB。测试实例跳过挂载，当前页面内的文件和 PlayerPrefs 留在内存。
                config.unityFileSystemInit = () => {};
                canvas.setAttribute("data-rev-automation", "enabled");
                installLegacyCadence(canvas);
            }
            return create.call(this, canvas, config, onProgress);
        };
    }

    window.addEventListener("load", configureLoader, true);
}

/** 返回受控的主文档启动脚本。浏览器调用端不能自己提供要执行的脚本。 */
export function revGameStartSource() {
    return "(" + startRevGameTest.toString() + ")()";
}
