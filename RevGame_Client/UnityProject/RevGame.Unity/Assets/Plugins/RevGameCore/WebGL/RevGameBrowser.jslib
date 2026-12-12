// 把托管退出请求发到这次 Unity 实例的画布，网页模板拥有 Player 的清理与关闭权。
mergeInto(LibraryManager.library, {
    // 网页连接按 Unity 实例分配编号，退出对局后清空回调和排队帧。
    $RevLanSockets: { next: 1, entries: {} },

    // 只查询浏览器能力，实际网络请求沿玩家授权入口建立。
    RevLanSupported: function () {
        return typeof WebSocket === "function" && typeof URL === "function" ? 1 : 0;
    },

    // 只连接实际桥接服务的固定端口和路径。公开试玩页默认使用本机，同网其它浏览器用桥打印的入口链接。
    RevLanOpen__deps: ["$RevLanSockets"],
    RevLanOpen: function () {
        try {
            var address = new URL(window.location.href).searchParams.get("lanBridge") || "127.0.0.1";
            var parts = address.split(".");
            if (parts.length !== 4 || !parts.every(function (s) {
                return /^(0|[1-9][0-9]{0,2})$/.test(s) && Number(s) <= 255;
            })) return 0;
            var a = Number(parts[0]), b = Number(parts[1]);
            if (!(address === "127.0.0.1" || a === 10 || (a === 172 && b >= 16 && b <= 31) ||
                  (a === 192 && b === 168))) return 0;

            var ws = new WebSocket("ws://" + address + ":47780/revgame/lan/v1", "revgame-lan-v1");
            var id = RevLanSockets.next++;
            var entry = { socket: ws, frames: [], closed: false };
            RevLanSockets.entries[id] = entry;
            ws.binaryType = "arraybuffer";
            ws.onmessage = function (event) {
                if (!(event.data instanceof ArrayBuffer) || !event.data.byteLength ||
                    event.data.byteLength > 16384 || entry.frames.length >= 64) {
                    entry.closed = true;
                    ws.close();
                    return;
                }
                entry.frames.push(new Uint8Array(event.data));
            };
            ws.onclose = ws.onerror = function () { entry.closed = true; };
            return id;
        } catch (error) {
            return 0;
        }
    },

    // -2 为等待连接，-1 为断开，0 为已连但暂无包，正值为写入托管缓冲的字节数。
    RevLanRead__deps: ["$RevLanSockets"],
    RevLanRead: function (handle, destination, capacity) {
        var entry = RevLanSockets.entries[handle];
        if (!entry || entry.closed) return -1;
        if (entry.socket.readyState !== WebSocket.OPEN) return -2;
        if (entry.frames.length === 0) return 0;
        var frame = entry.frames.shift();
        if (frame.length > capacity) return -1;
        HEAPU8.set(frame, destination);
        return frame.length;
    },

    // 发送使用独立副本，防止 Wasm 缓冲复用后污染尚未发出的棋步。
    RevLanSend__deps: ["$RevLanSockets"],
    RevLanSend: function (handle, source, length) {
        var entry = RevLanSockets.entries[handle];
        if (!entry || entry.closed || entry.socket.readyState !== WebSocket.OPEN ||
            length <= 0 || length > 16384 || entry.socket.bufferedAmount > 1048576) return 0;
        try {
            entry.socket.send(HEAPU8.slice(source, source + length));
            return 1;
        } catch (error) {
            return 0;
        }
    },

    // 先断开旧实例回调，避免浏览器晚到的关闭通知影响重进后的连接。
    RevLanClose__deps: ["$RevLanSockets"],
    RevLanClose: function (handle) {
        var entry = RevLanSockets.entries[handle];
        if (!entry) return;
        delete RevLanSockets.entries[handle];
        entry.socket.onmessage = entry.socket.onclose = entry.socket.onerror = null;
        entry.frames.length = 0;
        entry.socket.close();
    },

    // 唯一的网页 Key 控件只在 Agent 面板打开时存活，生命周期与 Unity 面板配对。
    $RevGameAgentKey: { input: null },

    // 记录和不可导出的 CryptoKey 在同一 IndexedDB 事务中替换或删除。
    $RevGameAgentStorage: {
        nextId: 1,
        jobs: {},

        // 浏览器按站点隔离数据库，同站点发布的不同游戏目录再按 URL 路径隔离。
        slot: function (name) {
            var path = location.pathname.replace(/\/index\.html$/, "/").replace(/\/+$/, "");
            return JSON.stringify([path, name]);
        },

        // 只在安全上下文使用浏览器原生存储。旧页面阻塞升级时及时返回错误。
        open: function () {
            return new Promise(function (resolve, reject) {
                if (!window.isSecureContext || !window.crypto || !window.crypto.subtle || !window.indexedDB) {
                    reject(new Error("Browser credential storage unavailable"));
                    return;
                }
                var blocked = false;
                var request = window.indexedDB.open("RevGame.AgentStorage", 1);
                request.onupgradeneeded = function () {
                    request.result.createObjectStore("credentials");
                };
                request.onblocked = function () {
                    blocked = true;
                    reject(new Error("Browser credential database blocked"));
                };
                request.onerror = function () { reject(request.error); };
                request.onsuccess = function () {
                    var db = request.result;
                    db.onversionchange = function () { db.close(); };
                    if (blocked) {
                        db.close();
                    } else {
                        resolve(db);
                    }
                };
            });
        },

        // 以事务完成作为写入确认。只读事务也取同一份记录，避免读取到不配对的 Key 和密文。
        transaction: function (operation, slot, record) {
            return RevGameAgentStorage.open().then(function (db) {
                return new Promise(function (resolve, reject) {
                    try {
                        var tx = db.transaction("credentials", operation === "load" ? "readonly" : "readwrite");
                        var store = tx.objectStore("credentials");
                        var request;
                        tx.oncomplete = function () { resolve(request.result); };
                        tx.onabort = function () { reject(tx.error); };
                        if (operation === "save") {
                            request = store.put(record, slot);
                        } else if (operation === "clear") {
                            request = store.delete(slot);
                        } else {
                            request = store.get(slot);
                        }
                    } catch (error) {
                        reject(error);
                    }
                }).finally(function () { db.close(); });
            });
        },

        // 先加密再写入。保存生成新的密钥和随机 IV，损坏记录会由 AES-GCM 认证拒绝。
        exchange: function (operation, slot, plain) {
            if (operation === "clear") {
                return RevGameAgentStorage.transaction(operation, slot).then(function () { return null; });
            }
            var crypto = window.crypto;
            var additionalData = new TextEncoder().encode(slot);
            if (operation === "save") {
                var iv = crypto.getRandomValues(new Uint8Array(12));
                return crypto.subtle.generateKey({ name: "AES-GCM", length: 256 }, false, ["encrypt", "decrypt"])
                    .then(function (key) {
                        return crypto.subtle.encrypt({ name: "AES-GCM", iv: iv, additionalData: additionalData }, key, plain)
                            .then(function (ciphertext) {
                                return RevGameAgentStorage.transaction(operation, slot, {
                                    version: 1, key: key, iv: iv, ciphertext: ciphertext
                                });
                            });
                    }).then(function () { return null; });
            }
            return RevGameAgentStorage.transaction(operation, slot).then(function (record) {
                if (record === undefined) {
                    return null;
                }
                if (record.version !== 1 || record.key.extractable || record.iv.length !== 12 || record.ciphertext.byteLength > 16400) {
                    throw new Error("Invalid encrypted browser record");
                }
                return crypto.subtle.decrypt({ name: "AES-GCM", iv: record.iv, additionalData: additionalData },
                    record.key, record.ciphertext).then(function (bytes) { return new Uint8Array(bytes); });
            });
        }
    },

    RevGame_BeginAgentStorage__deps: ["$RevGameAgentStorage"],
    // Wasm 字符串只在同步入口有效，复制后让 Web Crypto 和数据库异步完成。
    RevGame_BeginAgentStorage: function (operation, slot, json) {
        var storage = RevGameAgentStorage;
        var id = storage.nextId++;
        var job = { status: -2, bytes: null };
        storage.jobs[id] = job;
        var action = UTF8ToString(operation);
        var name = storage.slot(UTF8ToString(slot));
        var plain = action === "save" ? new TextEncoder().encode(UTF8ToString(json)) : null;
        Promise.resolve().then(function () { return storage.exchange(action, name, plain); })
            .then(function (bytes) {
                job.bytes = bytes;
                job.status = bytes === null ? -1 : bytes.length;
            }, function () { job.status = -3; })
            .finally(function () { if (plain !== null) { plain.fill(0); } });
        return id;
    },

    RevGame_PollAgentStorage__deps: ["$RevGameAgentStorage"],
    // 在 Wasm 当前提供的有界写入区拷贝一次结果，不跨浏览器帧保留指针。
    RevGame_PollAgentStorage: function (id, buffer, capacity) {
        var job = RevGameAgentStorage.jobs[id];
        if (!job || job.status > capacity) {
            return -3;
        }
        if (job.bytes !== null) {
            HEAPU8.set(job.bytes, buffer);
        }
        return job.status;
    },

    RevGame_ReleaseAgentStorage__deps: ["$RevGameAgentStorage"],
    // 消费方取走终态后清零解密结果，随后释放该请求。
    RevGame_ReleaseAgentStorage: function (id) {
        var job = RevGameAgentStorage.jobs[id];
        if (job && job.bytes !== null) {
            job.bytes.fill(0);
        }
        delete RevGameAgentStorage.jobs[id];
    },

    RevGame_RequestBrowserQuit__deps: ["$FS"],
    // 把最后一次存档写回交给宿主页。页面在 Player 停止之后调用此回调。
    RevGame_RequestBrowserQuit: function (savePrepared) {
        var canvas = Module.canvas;

        // Unity 退出会清除自动同步的定时器。等待在途事务后，再把虚拟文件系统里的最后一批改动写进 IndexedDB。
        function flushSaves() {
            return new Promise(function (resolve, reject) {
                var pollTimer;
                var deadline = setTimeout(function () {
                    clearTimeout(pollTimer);
                    reject(new Error("浏览器存档写回超时"));
                }, 5000);

                // IndexedDB 的回调确认本轮事务完成，失败由退出页面处理。
                function completed(error) {
                    clearTimeout(deadline);
                    if (error) {
                        reject(error);
                    } else {
                        resolve();
                    }
                }

                // 先等已有写回结束。重试也走这里，避免与尚未完成的事务重叠。
                function flushWhenIdle() {
                    if (FS.syncFSRequests > 0) {
                        pollTimer = setTimeout(flushWhenIdle, 25);
                        return;
                    }
                    try {
                        FS.syncfs(false, completed);
                    } catch (error) {
                        completed(error);
                    }
                }

                flushWhenIdle();
            });
        }

        // 让当前 Wasm 点击回调先返回，退出逻辑从下一次浏览器任务开始。
        setTimeout(function () {
            canvas.dispatchEvent(new CustomEvent("revgame:quit", { detail: savePrepared ? flushSaves : null }));
        }, 0);
    },

    // 将积分、规则和帧率无关的像素预算交给拥有画布的模板。下一轮浏览器帧再改绘制缓冲。
    RevGame_SetBattlePixelBudget: function (pixels) {
        var canvas = Module.canvas;
        canvas.dispatchEvent(new CustomEvent("revgame:pixel-budget", { detail: pixels }));
    },

    // 大厅和转场用各自编号提交画质申请，交接时同一个画布可同时持有它们。
    RevGame_SetNativeBackgroundPixels: function (owner, enabled) {
        Module.canvas.dispatchEvent(new CustomEvent("revgame:background-pixels", { detail: { owner: owner, enabled: enabled !== 0 } }));
    },

    RevGame_SetAgentKey__deps: ["$RevGameAgentKey"],
    // 使用真实密码控件，Ctrl+V、右键粘贴和退格交给浏览器。
    RevGame_SetAgentKey: function (value) {
        if (!RevGameAgentKey.input) {
            var input = document.createElement("input");
            input.type = "password";
            input.autocomplete = "off";
            input.spellcheck = false;
            input.maxLength = 512;
            input.setAttribute("aria-label", "DeepSeek API Key");
            input.id = "revgame-agent-key";
            Object.assign(input.style, {
                position: "fixed",
                display: "none",
                boxSizing: "border-box",
                border: "0",
                borderRadius: "999px",
                background: "transparent",
                color: "#142930",
                caretColor: "#142930",
                zIndex: "2",
                fontFamily: "system-ui, sans-serif"
            });
            Module.canvas.parentElement.appendChild(input);
            RevGameAgentKey.input = input;
        }
        RevGameAgentKey.input.value = value ? UTF8ToString(value) : "";
    },

    RevGame_LayoutAgentKey__deps: ["$RevGameAgentKey"],
    // 将 Unity 的归一化画布坐标换成浏览器 CSS 像素，布局在 C# 检测到尺寸变化时更新。
    RevGame_LayoutAgentKey: function (left, top, width, height) {
        var input = RevGameAgentKey.input;
        if (!input) {
            return;
        }
        var canvas = Module.canvas.getBoundingClientRect();
        var fieldHeight = height * canvas.height;
        Object.assign(input.style, {
            display: "block",
            left: (canvas.left + left * canvas.width) + "px",
            top: (canvas.top + top * canvas.height) + "px",
            width: (width * canvas.width) + "px",
            height: fieldHeight + "px",
            padding: "0 " + (fieldHeight * 0.72) + "px",
            fontSize: Math.max(14, fieldHeight * 0.36) + "px"
        });
    },

    RevGame_CopyAgentKey__deps: ["$RevGameAgentKey"],
    // 只在提交时把 UTF-8 复制进 Unity 借出的缓冲区，返回有效长度，避免跨侧释放内存。
    RevGame_CopyAgentKey: function (buffer, capacity) {
        var value = RevGameAgentKey.input ? RevGameAgentKey.input.value : "";
        var bytes = new TextEncoder().encode(value);
        var length = bytes.length;
        if (buffer && length <= capacity) {
            HEAPU8.set(bytes, buffer);
        } else {
            length = 0;
        }
        bytes.fill(0);
        return length;
    },

    RevGame_CloseAgentKey__deps: ["$RevGameAgentKey"],
    // 退场释放 DOM 和其中的输入草稿，防止覆盖下一张 Unity 面板。
    RevGame_CloseAgentKey: function () {
        if (RevGameAgentKey.input) {
            RevGameAgentKey.input.value = "";
            RevGameAgentKey.input.remove();
            RevGameAgentKey.input = null;
        }
    }
});
