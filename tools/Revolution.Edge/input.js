// DevTools 只对这次授权的标签页发送 Input 命令。定位、校验和回执都由本扩展负责。

// CDP 的 buttons 位掩码，拖拽移动时必须保留实际按下的按键。
const buttons = { left: 1, right: 2, middle: 4, back: 8, forward: 16 };
// CDP 的键盘修饰位。修饰键序列由真正的 keydown/keyup 控制。
const modifiers = { Alt: 1, Control: 2, Meta: 4, Shift: 8 };
// 非字母数字键需要浏览器能识别的实体键名和虚拟键值。
const specialKeys = {
    Alt: ["AltLeft", 18], Control: ["ControlLeft", 17], Meta: ["MetaLeft", 91], Shift: ["ShiftLeft", 16],
    ArrowLeft: ["ArrowLeft", 37], ArrowUp: ["ArrowUp", 38], ArrowRight: ["ArrowRight", 39], ArrowDown: ["ArrowDown", 40],
    Enter: ["Enter", 13], Escape: ["Escape", 27], Tab: ["Tab", 9], Backspace: ["Backspace", 8],
    Delete: ["Delete", 46], Insert: ["Insert", 45], Home: ["Home", 36], End: ["End", 35],
    PageUp: ["PageUp", 33], PageDown: ["PageDown", 34], " ": ["Space", 32]
};
// 常见标点的实体键位，keyPress 仍把调用者要输入的字符交给浏览器。
const punctuation = {
    "-": ["Minus", 189], "=": ["Equal", 187], "[": ["BracketLeft", 219], "]": ["BracketRight", 221],
    ";": ["Semicolon", 186], "'": ["Quote", 222], ",": ["Comma", 188], ".": ["Period", 190],
    "/": ["Slash", 191], "\\": ["Backslash", 220]
};

/** 用物理键位和 DOM key 构造键盘事件。可指定右侧修饰键、数字小键盘和布局差异。 */
function keyIdentity(step) {
    const key = step.key;
    if (!key) {
        throw new Error("键盘步骤需要 key。");
    }
    let identity = Object.hasOwn(specialKeys, key) ? specialKeys[key] : punctuation[key];
    if (/^[a-z]$/i.test(key)) {
        identity = [`Key${key.toUpperCase()}`, key.toUpperCase().charCodeAt(0)];
    } else if (/^\d$/.test(key)) {
        identity = [`Digit${key}`, key.charCodeAt(0)];
    } else if (/^F([1-9]|1\d|2[0-4])$/.test(key)) {
        identity = [key, 111 + Number(key.slice(1))];
    }
    const code = step.code ?? identity?.[0];
    if (!code) {
        throw new Error("这个 key 需要 code；连续文字或中文可使用 text 步骤。");
    }
    const location = /^Numpad/.test(code) ? 3 : code.endsWith("Right") ? 2 : code.endsWith("Left") ? 1 : 0;
    return { key, code, location: /^Arrow/.test(code) ? 0 : location, windowsVirtualKeyCode: step.keyCode ?? identity?.[1] ?? 0 };
}

/** 在任何浏览器事件发出前检查输入字段、接触点和整段等待预算。 */
function verify(steps, viewport) {
    /** 坐标是目标页面的 CSS 像素，避免测试误点窗口外部。 */
    function checkPoint(point) {
        if (!Number.isFinite(point.x) || !Number.isFinite(point.y)
                || point.x < 0 || point.y < 0 || point.x >= viewport.width || point.y >= viewport.height) {
            throw new Error("输入坐标超出当前标签页的 CSS 视口。");
        }
    }
    let waitMs = 0;
    let touch = [];
    for (const step of steps) {
        if (["move", "mouseDown", "mouseUp", "click", "wheel"].includes(step.type)) {
            checkPoint(step);
        } else if (step.type.startsWith("key")) {
            keyIdentity(step);
        } else if (step.type === "text" && typeof step.text !== "string") {
            throw new Error("text 步骤需要文字。");
        } else if (step.type === "touchStart" || step.type === "touchMove") {
            const points = step.points ?? [];
            const ids = points.map(point => point.id).sort((a, b) => a - b);
            if (!ids.length || new Set(ids).size !== ids.length
                    || (step.type === "touchStart" ? !!touch.length : touch.join(",") !== ids.join(","))) {
                throw new Error("触控需要先开始、再移动同一组接触点，最后结束。");
            }
            points.forEach(checkPoint);
            touch = ids;
        } else if (step.type === "touchEnd" || step.type === "touchCancel") {
            touch = [];
        } else if (step.type === "wait") {
            waitMs += step.ms ?? 0;
        }
    }
    if (waitMs > 15000) {
        throw new Error("单段输入的总等待时间最多 15 秒。");
    }
}

/** 等待手势间隔。取消时立刻停止等候，归还计时器和监听。 */
function idle(ms, signal) {
    return new Promise((resolve, reject) => {
        /** 两种完成路径都借用这段清理。 */
        function done() {
            clearTimeout(timer);
            signal.removeEventListener("abort", abort);
        }
        /** 浏览器丢失文档租约时立即结束等待。 */
        function abort() {
            done();
            reject(signal.reason);
        }
        const timer = setTimeout(() => {
            done();
            resolve();
        }, ms);
        signal.addEventListener("abort", abort, { once: true });
        if (signal.aborted) {
            abort();
        }
    });
}

/** 使用绑定时已经打开的调试连接发送浏览器输入。每段结束归还按键，整个绑定结束才释放连接。 */
export async function runInput(target, steps, inspect, signal) {
    const viewport = await inspect();
    verify(steps, viewport);
    const debuggee = { tabId: target.tabId };
    const pressed = new Map();
    const held = new Map();
    let position = { x: 0, y: 0 };
    let fingers = false;
    let dispatched = 0;
    let loaderId;

    /** 向浏览器发送本扩展声明的固定 CDP 方法。 */
    const send = (method, args = {}) => chrome.debugger.sendCommand(debuggee, method, args);
    /** 根文档每次跨页都有新的 loaderId，输入不得跟随标签页导航。 */
    const currentLoader = async () => (await send("Page.getFrameTree")).frameTree.frame.loaderId;
    /** 读取仍按住的修饰键。抬起事件排除正在释放的实体键，另一个同名修饰键仍有效。 */
    const mask = released => [...held.values()].reduce((value, info) =>
        value | (info.code === released ? 0 : modifiers[info.key] ?? 0), 0);

    /** 输入操作前检查取消和根文档身份。 */
    async function guard() {
        signal.throwIfAborted();
        if (await currentLoader() !== loaderId) {
            throw new Error("标签页已换文档，停止本轮输入。");
        }
        signal.throwIfAborted();
    }

    /** 发送鼠标或笔输入，移动时携带已按键位以保留原生拖动行为。 */
    async function mouse(type, step, button = "none") {
        position = { x: step.x, y: step.y };
        const bit = buttons[button] ?? 0;
        const clickCount = step.clickCount ?? 1;
        if (type === "mousePressed") {
            pressed.set(button, clickCount);
        }
        const heldButtons = [...pressed.keys()].reduce((value, key) => value | buttons[key], 0);
        const args = {
            ...position, type, button, buttons: type === "mouseReleased" ? heldButtons & ~bit : heldButtons,
            modifiers: mask(), pointerType: step.pointerType ?? "mouse"
        };
        if (bit) {
            args.clickCount = clickCount;
        }
        if (type === "mouseWheel") {
            args.deltaX = step.deltaX ?? 0;
            args.deltaY = step.deltaY ?? 0;
        }
        await send("Input.dispatchMouseEvent", args);
        if (type === "mouseReleased") {
            pressed.delete(button);
        }
    }

    /** 发送实体键与文本。组合键屏蔽直接插字，浏览器仍运行正常的键盘处理。 */
    async function keyboard(down, step) {
        const info = keyIdentity(step);
        const repeat = down && held.has(info.code);
        if (down) {
            held.set(info.code, info);
        }
        const mods = mask(down ? undefined : info.code);
        const text = down && !(mods & 7) ? step.text ?? (info.key === "Enter" ? "\r" : info.key.length === 1 ? info.key : "") : "";
        await send("Input.dispatchKeyEvent", {
            ...info, type: down ? text ? "keyDown" : "rawKeyDown" : "keyUp", modifiers: mods, text, autoRepeat: repeat
        });
        if (!down) {
            held.delete(info.code);
        }
    }

    /** 将已预检的步骤交给浏览器原生输入通道。双击用两次正常的按下和抬起。 */
    async function dispatch(step) {
        const button = step.button ?? "left";
        switch (step.type) {
            case "move": return mouse("mouseMoved", step);
            case "mouseDown": return mouse("mousePressed", step, button);
            case "mouseUp": return mouse("mouseReleased", step, button);
            case "wheel": return mouse("mouseWheel", step);
            case "click":
                for (let i = 1; i <= (step.clickCount ?? 1); i++) {
                    await mouse("mousePressed", { ...step, clickCount: i }, button);
                    await guard();
                    await mouse("mouseReleased", { ...step, clickCount: i }, button);
                }
                return;
            case "keyDown": return keyboard(true, step);
            case "keyUp": return keyboard(false, step);
            case "keyPress":
                await keyboard(true, step);
                await guard();
                return keyboard(false, step);
            case "text": return send("Input.insertText", { text: step.text });
            case "wait": return idle(step.ms ?? 0, signal);
            case "touchStart":
            case "touchMove":
            case "touchEnd":
            case "touchCancel":
                fingers = step.type === "touchStart" || step.type === "touchMove";
                return send("Input.dispatchTouchEvent", {
                    type: step.type, touchPoints: fingers ? step.points : [], modifiers: mask()
                });
            default: throw new Error("未知浏览器输入步骤。");
        }
    }

    signal.throwIfAborted();
    let cleanup = true;
    try {
        loaderId = await currentLoader();
        // 读取调试目标期间也可能导航。再由绑定的 documentId 核对主文档。
        await inspect();
        for (const step of steps) {
            await guard();
            await dispatch(step);
            dispatched++;
        }
    } finally {
        try {
            if (loaderId && await currentLoader() === loaderId) {
                if (fingers) {
                    await send("Input.dispatchTouchEvent", { type: "touchCancel", touchPoints: [] });
                }
                for (const [button, clickCount] of pressed) {
                    await mouse("mouseReleased", { ...position, clickCount }, button);
                }
                for (const info of [...held.values()].reverse()) {
                    await keyboard(false, { key: info.key, code: info.code, keyCode: info.windowsVirtualKeyCode });
                }
            }
        } catch {
            cleanup = false;
        }
    }
    if (!cleanup) {
        throw new Error("浏览器输入已结束，但未能确认全部按键释放。");
    }
    return { dispatched, released: true, tabId: target.tabId };
}
