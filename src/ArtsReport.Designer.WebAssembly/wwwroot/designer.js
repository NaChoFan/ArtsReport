const artsReportPointerTrackers = new Map();
const artsReportPointerStates = new Map();
let artsReportPalettePointerTracker = null;

// WebView2 或宿主安全代理在少数机器上会中断一次性下载 2-3MB 的 dotnet.native.wasm，
// 但同一资源的小范围请求可以稳定完成。仅对桌面回环地址启用分段加载；公网 Server 继续使用
// Blazor 的标准下载、压缩和缓存路径。拼接后重新校验启动清单里的 SHA-256，不能因兼容传输降低完整性。
const artsReportFetchLoopbackRuntimeInChunks = async (uri, integrity) => {
    const chunkSize = 256 * 1024;
    const chunks = [];
    let totalLength = 0;
    let offset = 0;

    while (totalLength === 0 || offset < totalLength) {
        const end = offset + chunkSize - 1;
        const response = await fetch(uri, {
            method: "GET",
            headers: { Range: `bytes=${offset}-${end}` },
            credentials: "same-origin",
            cache: "no-store"
        });
        if (response.status !== 206) {
            throw new Error(`运行时分段请求失败：HTTP ${response.status}，范围 ${offset}-${end}`);
        }

        const contentRange = response.headers.get("Content-Range") || "";
        const rangeMatch = /^bytes\s+(\d+)-(\d+)\/(\d+)$/i.exec(contentRange);
        if (!rangeMatch) throw new Error(`运行时分段响应缺少有效 Content-Range：${contentRange || "未提供"}`);
        const rangeStart = Number(rangeMatch[1]);
        const rangeEnd = Number(rangeMatch[2]);
        totalLength = Number(rangeMatch[3]);
        if (rangeStart !== offset || rangeEnd < rangeStart || !Number.isSafeInteger(totalLength) || totalLength <= 0) {
            throw new Error(`运行时分段范围无效：${contentRange}`);
        }

        const bytes = new Uint8Array(await response.arrayBuffer());
        if (bytes.byteLength !== rangeEnd - rangeStart + 1) {
            throw new Error(`运行时分段长度不匹配：期望 ${rangeEnd - rangeStart + 1}，实际 ${bytes.byteLength}`);
        }
        chunks.push(bytes);
        offset = rangeEnd + 1;
    }

    const runtime = new Uint8Array(totalLength);
    let writeOffset = 0;
    for (const chunk of chunks) {
        runtime.set(chunk, writeOffset);
        writeOffset += chunk.byteLength;
    }

    if (integrity?.startsWith("sha256-")) {
        const digest = new Uint8Array(await crypto.subtle.digest("SHA-256", runtime));
        const actualIntegrity = `sha256-${btoa(String.fromCharCode(...digest))}`;
        if (actualIntegrity !== integrity) throw new Error("运行时分段下载的 SHA-256 校验失败。");
    }

    return new Response(runtime, {
        status: 200,
        headers: { "Content-Type": "application/wasm", "Content-Length": String(runtime.byteLength) }
    });
};

const artsReportLoadBootResource = (type, name, defaultUri, integrity) => {
    if (type !== "dotnetwasm" || name !== "dotnet.native.wasm") return undefined;
    const resourceUri = new URL(defaultUri, document.baseURI);
    if (resourceUri.hostname !== "127.0.0.1" && resourceUri.hostname !== "localhost" && resourceUri.hostname !== "::1") return undefined;
    return artsReportFetchLoopbackRuntimeInChunks(resourceUri.toString(), integrity);
};

window.artsReportStartBlazor = () => Blazor.start({ loadBootResource: artsReportLoadBootResource });

// 只检查入口节点，避免超时回调读取整份报表正文，或误把同名报表内容替换成错误面板。
const artsReportStartupDiagnostics = {
    render: function (timedOut, reason) {
        const app = window.document?.getElementById("app");
        if (app?.firstElementChild?.id !== "designer-loading") return;

        app.replaceChildren();
        const panel = window.document.createElement("main");
        panel.className = "designer-startup-error";
        const title = window.document.createElement("h1");
        title.textContent = "设计器启动失败";
        const summary = window.document.createElement("p");
        summary.textContent = timedOut
            ? "WebAssembly 运行时在 15 秒内没有完成启动，请检查本地宿主资源或重新加载。"
            : "WebAssembly 运行时未能启动，下面保留了浏览器返回的错误。";
        panel.append(title, summary);
        if (!timedOut) {
            const details = window.document.createElement("pre");
            details.textContent = reason instanceof Error ? (reason.stack || reason.message) : String(reason || "未知启动错误");
            panel.append(details);
        }
        const retry = window.document.createElement("button");
        retry.type = "button";
        retry.textContent = "重新加载设计器";
        retry.addEventListener("click", () => window.location.reload());
        panel.append(retry);
        app.append(panel);
    }
};

if (window.document?.getElementById) {
    window.addEventListener("error", event => artsReportStartupDiagnostics.render(false, event.error || event.message));
    window.addEventListener("unhandledrejection", event => artsReportStartupDiagnostics.render(false, event.reason));
    window.setTimeout(() => artsReportStartupDiagnostics.render(true), 15000);
}

// Blazor WebAssembly 建立 .NET -> JS 指针跟踪存在一个很短的异步窗口。用户快速按下并立即拖动时，
// pointermove / pointerup 可能先于 startPointerTracking 到达；在捕获阶段保留最新原生状态，随后补交，
// 避免控件表现为“可以选中但拖不动”。PointerId 在下一次按下时会覆盖旧值，集合不会随移动事件增长。
const rememberPointerEnd = event => {
    const previous = artsReportPointerStates.get(event.pointerId);
    // 取消事件在部分宿主中返回 (0,0)，延迟注册时也必须保留最后有效按压坐标。
    const position = event.type === "pointercancel" && previous ? previous : event;
    artsReportPointerStates.set(event.pointerId, {
        clientX: position.clientX, clientY: position.clientY,
        pointerId: event.pointerId, isDown: false, type: event.type
    });
};
if (window.addEventListener) {
    window.addEventListener("pointerdown", event => {
        // 画布会阻止原生聚焦。先提交坐标或原位文字，避免旧对象在失焦时被重新选中。
        const active = window.document?.activeElement;
        if (active !== event.target && active?.matches?.("input[data-component-geometry], .component-inline-editor, .structured-inline-editor")) active.blur();
        artsReportPointerStates.set(event.pointerId, {
            startX: event.clientX, startY: event.clientY, clientX: event.clientX, clientY: event.clientY,
            pointerId: event.pointerId, isDown: true
        });
    }, true);
    window.addEventListener("pointermove", event => {
        const state = artsReportPointerStates.get(event.pointerId);
        // 释放后冻结终点；普通悬停不能改写尚待异步注册消费的本次拖动结果。
        if (state?.isDown) artsReportPointerStates.set(event.pointerId, { ...state, clientX: event.clientX, clientY: event.clientY });
    }, true);
    window.addEventListener("pointerup", rememberPointerEnd, true);
    window.addEventListener("pointercancel", rememberPointerEnd, true);
}

window.artsReportDesigner = {
    // 只解码用户选择的静态 PNG。在分配像素之前限制尺寸并排除动画。
    async validateWatermarkPng(bytes) {
        if (!bytes || bytes.length < 57 || bytes.length > 8 * 1024 * 1024) return false;
        const view = new DataView(bytes.buffer, bytes.byteOffset, bytes.byteLength);
        if (view.getUint32(0) !== 0x89504e47 || view.getUint32(4) !== 0x0d0a1a0a ||
            view.getUint32(8) !== 13 || view.getUint32(12) !== 0x49484452) return false;
        const width = view.getUint32(16), height = view.getUint32(20);
        if (!width || !height || width > 8192 || height > 8192 || width * height > 16000000) return false;
        let complete = false, pixels = false;
        for (let offset = 33; offset + 12 <= bytes.length;) {
            const length = view.getUint32(offset), type = view.getUint32(offset + 4);
            offset += length + 12;
            if (offset > bytes.length || type === 0x6163544c || type === 0x49484452) return false;
            if (type === 0x49444154) pixels = true;
            if (type === 0x49454e44) {
                complete = length === 0 && offset === bytes.length;
                break;
            }
        }
        if (!complete || !pixels) return false;
        let bitmap;
        try {
            bitmap = await createImageBitmap(new Blob([bytes], {type:"image/png"}));
            return bitmap.width === width && bitmap.height === height;
        } catch {
            return false;
        } finally {
            bitmap?.close();
        }
    },

    // 表达式草稿只把光标选区传给 .NET；模型提交由确认按钮统一完成。
    expressionSelection: element => [element.selectionStart ?? 0, element.selectionEnd ?? 0],
    focusExpression: (element, position) => {
        element.focus({ preventScroll: true });
        element.setSelectionRange(position, position);
    },
    getElementSize: function (element) {
        return { width: element.clientWidth, height: element.clientHeight };
    },
    keepInViewport: function (element, clientX, clientY) {
        if (!element) return;
        const margin = 8;
        const left = Math.max(margin, Math.min(clientX, window.innerWidth - element.offsetWidth - margin));
        const top = Math.max(margin, Math.min(clientY, window.innerHeight - element.offsetHeight - margin));
        element.style.left = `${left}px`;
        element.style.top = `${top}px`;
        const firstButton = element.querySelector("button:not(:disabled)");
        if (firstButton) firstButton.focus();
    },
    focusAndSelect: function (element) {
        if (!element) return;
        element.focus();
        if (element.select) element.select();
    },
    focusElement: function (element) {
        // Pointer 操作可能从组件内部元素开始。显式把焦点交还画布，确保 Ctrl+Z、Delete、方向键
        // 等设计器快捷键在一次拖动或缩放后立即可用。
        if (element && element.focus) element.focus({ preventScroll: true });
    },
    revealValidationSelection: function (panel) {
        // 只在发起定位的设计器中寻找渲染完成的实际选区，模板名称不参与 CSS 选择器拼接。
        const canvas = panel?.closest(".designer-root")?.querySelector(".canvas-host");
        if (!canvas) return;
        const target = canvas.querySelector(".primary-selected .selected-table-cell") ||
            canvas.querySelector(".primary-selected") || canvas.querySelector(".band-surface.selected") ||
            canvas.querySelector(".page-surface");
        if (!target) return;
        target.scrollIntoView({ block: "nearest", inline: "nearest" });
        canvas.focus({ preventScroll: true });
    },
    getScrollViewport: function (element) {
        const bounds = element.getBoundingClientRect();
        return {
            left: bounds.left,
            top: bounds.top,
            width: element.clientWidth,
            height: element.clientHeight,
            scrollLeft: element.scrollLeft,
            scrollTop: element.scrollTop,
            scrollWidth: element.scrollWidth,
            scrollHeight: element.scrollHeight
        };
    },
    scrollBy: function (element, left, top) {
        element.scrollLeft += left;
        element.scrollTop += top;
    },
    capturePointer: function (element, pointerId) {
        if (element && element.setPointerCapture) element.setPointerCapture(pointerId);
    },
    releasePointer: function (element, pointerId) {
        if (element && element.hasPointerCapture && element.hasPointerCapture(pointerId)) element.releasePointerCapture(pointerId);
    },
    startPointerTracking: function (element, dotnet, pointerId) {
        // Pointer Capture 在部分 WebView 或元素重绘期间可能失败；窗口监听保证拖出原控件后仍收到事件。
        this.stopPointerTracking(element, pointerId);
        let pending = false;
        let finishing = false;
        let stopped = false;
        let animationFrame = 0;
        let latestMove = null;
        // 按下即让画布捕获会把单击和双击改派给外层，表格、交叉表和文本都收不到原生点击。
        // 窗口从按下就开始监听，超过编辑阈值才把捕获移交画布，拖动时也不会误选单元格。
        const start = artsReportPointerStates.get(pointerId);
        let captured = false;
        const captureDrag = event => {
            if (captured || !element?.setPointerCapture) return;
            if (start && Math.hypot(event.clientX - start.startX, event.clientY - start.startY) < 3) return;
            captured = true;
            try { element.setPointerCapture(pointerId); }
            catch (_) { /* 宿主不支持捕获时仍由窗口监听完整跟踪。 */ }
        };
        const enqueueLatestMove = async () => {
            animationFrame = 0;
            if (stopped || pending) return;
            // 前一帧仍在 WASM 中布局时只保留最新坐标。释放时直接补交最终位置，避免回放整串过期帧。
            while (latestMove) {
                const current = latestMove;
                latestMove = null;
                pending = true;
                try {
                    // 异步注册前已经松手的情形也要先返回给调用方，避免重入同一段互操作。
                    if (finishing) await Promise.resolve();
                    if (!stopped) await dotnet.invokeMethodAsync("ContinueTrackedPointer", current.clientX, current.clientY, current.pointerId);
                } catch (_) {
                    // 单帧失败仍须处理下一帧和释放，避免画布留在拖动状态。
                } finally {
                    pending = false;
                }
                if (stopped) return;
                if (!finishing) break;
            }
            if (finishing) {
                stopped = true;
                artsReportPointerTrackers.delete(pointerId);
                await dotnet.invokeMethodAsync("EndTrackedPointer");
            } else if (latestMove) {
                animationFrame = window.requestAnimationFrame(enqueueLatestMove);
            }
        };
        const move = event => {
            if (event.pointerId !== pointerId) return;
            captureDrag(event);
            // 画布内外统一走窗口级主链。部分 WebView 会在 Pointer Capture 成功后仍吞掉 Blazor
            // 的冒泡 pointermove；若只把窗口监听当作画布外兜底，就会出现“能选中但拖不动”。
            event.preventDefault();
            // 已接管的移动必须与释放一样独占：否则原生画布入口会先处理新坐标，
            // 排队中的窗口回调随后又回放旧坐标，还可能重复触发自动滚屏。
            // 未建立窗口跟踪时不拦截，画布原生入口仍可兜底。
            event.stopImmediatePropagation?.();
            latestMove = { clientX: event.clientX, clientY: event.clientY, pointerId: event.pointerId };
            // 原生 pointermove 频率可能远高于屏幕刷新率；每帧只回传最新坐标，避免 WASM 队列积压造成拖动滞后。
            if (!pending && !animationFrame) animationFrame = window.requestAnimationFrame(enqueueLatestMove);
        };
        const detach = () => {
            if (animationFrame) window.cancelAnimationFrame(animationFrame);
            animationFrame = 0;
            window.removeEventListener("pointermove", move, true);
            window.removeEventListener("pointerup", finish, true);
            window.removeEventListener("pointercancel", finish, true);
        };
        const finish = event => {
            if (event.pointerId !== pointerId) return;
            // 此监听运行在 window 捕获阶段。若继续让同一个 pointerup 冒泡到组件，Blazor 的
            // EndCanvasPointer 会立即清空拖动事务，而下面串行队列中的最后一个 move 尚未执行，
            // 最终就会表现为“控件能选中但拖不动”。跟踪器接管释放后必须独占该事件；只有
            // 跟踪器尚未建立的极短点击，才由组件上的 pointerup 兜底提交。
            // 异步窗口内补交的 pendingState 是精简状态对象，不带 DOM Event 方法。
            event.preventDefault?.();
            event.stopImmediatePropagation?.();
            detach();
            if (element && element.hasPointerCapture && element.hasPointerCapture(pointerId)) element.releasePointerCapture(pointerId);
            // 快速拖动可能没有最后一帧 pointermove；松手坐标才是最终落点。
            // pointercancel 不使用取消事件可能失真的坐标，保留最后有效预览位置。
            if (event.type !== "pointercancel") {
                latestMove = { clientX: event.clientX, clientY: event.clientY, pointerId };
            }
            finishing = true;
            enqueueLatestMove();
        };
        const stop = () => {
            stopped = true;
            latestMove = null;
            detach();
            artsReportPointerTrackers.delete(pointerId);
        };
        artsReportPointerTrackers.set(pointerId, { element, stop });
        window.addEventListener("pointermove", move, { capture: true, passive: false });
        window.addEventListener("pointerup", finish, true);
        window.addEventListener("pointercancel", finish, true);
        const pendingState = artsReportPointerStates.get(pointerId);
        if (pendingState) {
            // 跟踪器建立前发生的最后一次移动必须补交；若鼠标已经松开，还要按 move -> up 的顺序提交事务。
            latestMove = pendingState;
            if (pendingState.isDown) {
                captureDrag(pendingState);
                if (!animationFrame) animationFrame = window.requestAnimationFrame(enqueueLatestMove);
            } else {
                finish(pendingState);
            }
        }
    },
    stopPointerTracking: function (element, pointerId) {
        artsReportPointerTrackers.get(pointerId)?.stop();
        if (element && element.hasPointerCapture && element.hasPointerCapture(pointerId)) element.releasePointerCapture(pointerId);
    },
    stopAllPointerTracking: function (element) {
        for (const tracker of artsReportPointerTrackers.values()) {
            if (tracker.element === element) tracker.stop();
        }
    },
    startPalettePointerTracking: function (dotnet, pointerId, startX, startY, icon, label) {
        // 工具箱和画布不在同一 DOM 分支，必须从 window 跟踪完整 Pointer 生命周期。
        // 直接使用 Pointer Events 也能覆盖 Avalonia WebView、触摸板和触控笔，不依赖 HTML5 drag/drop。
        this.stopPalettePointerTracking();
        const tracker = {
            dotnet,
            pointerId,
            startX,
            startY,
            moved: false,
            target: null,
            ghost: null
        };
        const resolveTarget = (clientX, clientY) => {
            const hit = document.elementFromPoint(clientX, clientY);
            if (!hit) return null;
            const container = hit.closest("[data-report-container-id]");
            const band = (container || hit).closest("[data-report-band-id]");
            if (!band) return null;
            const target = container || band;
            const bounds = target.getBoundingClientRect();
            const width = Number(target.dataset.reportWidth);
            const height = Number(target.dataset.reportHeight);
            if (!Number.isFinite(width) || !Number.isFinite(height) || bounds.width <= 0 || bounds.height <= 0) return null;
            return {
                element: target,
                bandId: band.dataset.reportBandId,
                containerId: container ? container.dataset.reportContainerId : null,
                left: Math.max(0, Math.min(width, (clientX - bounds.left) / bounds.width * width)),
                top: Math.max(0, Math.min(height, (clientY - bounds.top) / bounds.height * height))
            };
        };
        const clearVisuals = () => {
            if (tracker.target) tracker.target.element.classList.remove("palette-pointer-target");
            if (tracker.ghost) tracker.ghost.remove();
            tracker.target = null;
            tracker.ghost = null;
        };
        const move = event => {
            if (event.pointerId !== pointerId) return;
            if (!tracker.moved && Math.hypot(event.clientX - tracker.startX, event.clientY - tracker.startY) < 4) return;
            tracker.moved = true;
            event.preventDefault();
            if (!tracker.ghost) {
                tracker.ghost = document.createElement("div");
                tracker.ghost.className = "palette-pointer-ghost";
                const iconElement = document.createElement("strong");
                iconElement.textContent = icon || "＋";
                const labelElement = document.createElement("span");
                labelElement.textContent = label || "组件";
                tracker.ghost.append(iconElement, labelElement);
                document.body.appendChild(tracker.ghost);
            }
            tracker.ghost.style.left = `${event.clientX + 14}px`;
            tracker.ghost.style.top = `${event.clientY + 14}px`;
            const nextTarget = resolveTarget(event.clientX, event.clientY);
            if (tracker.target?.element !== nextTarget?.element) {
                if (tracker.target) tracker.target.element.classList.remove("palette-pointer-target");
                if (nextTarget) nextTarget.element.classList.add("palette-pointer-target");
            }
            tracker.target = nextTarget;
        };
        const finish = event => {
            if (event.pointerId !== pointerId) return;
            // 松手前的最后一帧可能还在报表带内。松手已在外面时必须取消，不沿用旧的悬停位置。
            const target = resolveTarget(event.clientX, event.clientY);
            const completedDrag = tracker.moved;
            if (completedDrag) {
                // 窗口捕获阶段必须截断事件，否则 Band 自己的 pointerup 会抢先按错误的冒泡 Offset 提交一次。
                event.preventDefault();
                event.stopImmediatePropagation();
            }
            this.stopPalettePointerTracking();
            if (!completedDrag) return;
            // 阻止拖动结束后浏览器合成 click，避免字段既落到目标又按“单击添加”重复创建。
            const blockClick = clickEvent => {
                clickEvent.preventDefault();
                clickEvent.stopImmediatePropagation();
                window.removeEventListener("click", blockClick, true);
            };
            window.addEventListener("click", blockClick, true);
            window.setTimeout(() => window.removeEventListener("click", blockClick, true), 0);
            if (target) dotnet.invokeMethodAsync("CompletePalettePointerDrag", target.bandId, target.containerId, target.left, target.top);
            else dotnet.invokeMethodAsync("CancelTrackedPaletteDrag");
        };
        const cancel = event => {
            if (event.pointerId !== pointerId) return;
            this.stopPalettePointerTracking();
            dotnet.invokeMethodAsync("CancelTrackedPaletteDrag");
        };
        tracker.move = move;
        tracker.finish = finish;
        tracker.cancel = cancel;
        tracker.clearVisuals = clearVisuals;
        artsReportPalettePointerTracker = tracker;
        window.addEventListener("pointermove", move, { capture: true, passive: false });
        window.addEventListener("pointerup", finish, true);
        window.addEventListener("pointercancel", cancel, true);
    },
    stopPalettePointerTracking: function () {
        const tracker = artsReportPalettePointerTracker;
        if (!tracker) return;
        window.removeEventListener("pointermove", tracker.move, true);
        window.removeEventListener("pointerup", tracker.finish, true);
        window.removeEventListener("pointercancel", tracker.cancel, true);
        tracker.clearVisuals();
        artsReportPalettePointerTracker = null;
    },
    filterPropertyInspector: function (element, query, category) {
        if (!element) return;
        const normalized = (query || "").trim().toLocaleLowerCase();
        const selectedCategory = category || "all";
        const fixed = new Set(["dock-toggle", "property-filter", "property-categories", "property-filter-empty"]);
        const candidates = Array.from(element.children).filter(child =>
            child.tagName !== "H2" && !Array.from(fixed).some(name => child.classList.contains(name)));
        const classify = child => {
            if (child.dataset.propertyCategory) return child.dataset.propertyCategory;
            const text = (child.textContent || "").toLocaleLowerCase();
            if (child.classList.contains("script-editor") || /beforeprint|afterdata|afterprint|startreport|finishreport|click|脚本事件|报表脚本/.test(text)) return "script";
            if (child.classList.contains("appearance-editor") || /字体|字号|前景色|背景色|边框|粗体|斜体|条件格式|全局样式|颜色|填充/.test(text)) return "appearance";
            if (/^名称$|输出可见|锁定位置|类型|删除报表带|上移报表带|下移报表带|页面名称|双遍渲染/.test(text.trim())) return "general";
            if (/镜像页边距|不限制页面高度|动态位移|停靠|锚定|可增长|可收缩|延伸至 band|允许跨页|页面空间不足|贴靠页面|保持同页|^左|^上|^宽|^高/.test(text.trim())) return "layout";
            return "data";
        };
        let visibleCount = 0;
        for (const child of candidates) {
            const categoryMatches = selectedCategory === "all" || classify(child) === selectedCategory;
            const queryMatches = !normalized || (child.textContent || "").toLocaleLowerCase().includes(normalized);
            const visible = categoryMatches && queryMatches;
            child.hidden = !visible;
            if (visible) visibleCount++;
            if (child.tagName === "DETAILS") {
                // 仅在搜索命中时临时展开。普通重绘和分类切换保留用户的手动选择。
                const beforeSearch = child.dataset.artsReportOpenBeforeSearch;
                if (normalized && visible) {
                    if (beforeSearch === undefined) {
                        child.dataset.artsReportOpenBeforeSearch = String(child.open);
                        child.open = true;
                    }
                } else if (beforeSearch !== undefined) {
                    child.open = beforeSearch === "true";
                    delete child.dataset.artsReportOpenBeforeSearch;
                }
                if (typeof child.querySelectorAll === "function") {
                    for (const nested of child.querySelectorAll("details")) {
                        const nestedBefore = nested.dataset.artsReportOpenBeforeSearch;
                        const nestedMatches = normalized && visible && (nested.textContent || "").toLocaleLowerCase().includes(normalized);
                        if (nestedMatches) {
                            if (nestedBefore === undefined) {
                                nested.dataset.artsReportOpenBeforeSearch = String(nested.open);
                                nested.open = true;
                            }
                        } else if (nestedBefore !== undefined) {
                            nested.open = nestedBefore === "true";
                            delete nested.dataset.artsReportOpenBeforeSearch;
                        }
                    }
                }
            }
        }
        const empty = element.querySelector(":scope > .property-filter-empty");
        if (empty) empty.hidden = (!normalized && selectedCategory === "all") || visibleCount > 0;
    },
    // 仅处理本次预览已内嵌的位图。在渲染 HTML 前生成独立 PNG，打印无需再访问画布或执行脚本。
    previewColorKey: async function (source, color) {
        const match = /^#?([0-9a-f]{6})$/i.exec(color);
        if (!match || !/^data:image\/(?:png|bmp|gif|jpe?g|webp);base64,/i.test(source)) return null;
        const image = new Image();
        image.src = source;
        try {
            await image.decode();
            if (!image.naturalWidth || !image.naturalHeight || image.naturalWidth * image.naturalHeight > 16000000) return null;
            const keyed = window.artsReportDesigner.keyedCanvas(image, parseInt(match[1], 16));
            return keyed.toDataURL("image/png");
        } catch (_) { return null; }
    },
    keyedCanvas: function (image, key) {
        const keyRed = (key >> 16) & 255;
        const keyGreen = (key >> 8) & 255;
        const keyBlue = key & 255;
        const keyed = document.createElement("canvas");
        keyed.width = Math.max(1, image.naturalWidth);
        keyed.height = Math.max(1, image.naturalHeight);
        const keyedContext = keyed.getContext("2d", { willReadFrequently: true });
        keyedContext.drawImage(image, 0, 0);
        const pixels = keyedContext.getImageData(0, 0, keyed.width, keyed.height);
        for (let index = 0; index < pixels.data.length; index += 4) {
            if (pixels.data[index] === keyRed && pixels.data[index + 1] === keyGreen && pixels.data[index + 2] === keyBlue) pixels.data[index + 3] = 0;
        }
        keyedContext.putImageData(pixels, 0, 0);
        return keyed;
    },
    renderPictureColorKeys: function (root) {
        if (!root) return;
        for (const canvas of root.querySelectorAll("canvas.designer-picture-color-key")) {
            const source = canvas.dataset.pictureSource || "";
            const color = canvas.dataset.pictureColorKey || "";
            const tiled = canvas.dataset.pictureTile === "true";
            const signature = `${source}|${color}|${tiled}|${canvas.clientWidth}|${canvas.clientHeight}`;
            if (!source || canvas.dataset.pictureColorKeySignature === signature) continue;
            canvas.dataset.pictureColorKeySignature = signature;
            const match = /^#?([0-9a-f]{6})$/i.exec(color);
            if (!match) continue;
            const key = parseInt(match[1], 16);
            const image = new Image();
            if (/^https?:/i.test(source)) image.crossOrigin = "anonymous";
            image.onload = () => {
                try {
                    const keyed = window.artsReportDesigner.keyedCanvas(image, key);
                    const context = canvas.getContext("2d");
                    if (tiled) {
                        const ratio = window.devicePixelRatio || 1;
                        canvas.width = Math.max(1, Math.round(canvas.clientWidth * ratio));
                        canvas.height = Math.max(1, Math.round(canvas.clientHeight * ratio));
                        context.scale(ratio, ratio);
                        context.fillStyle = context.createPattern(keyed, "repeat");
                        context.fillRect(0, 0, canvas.clientWidth, canvas.clientHeight);
                    } else {
                        canvas.width = keyed.width;
                        canvas.height = keyed.height;
                        context.drawImage(keyed, 0, 0);
                    }
                } catch (_) {
                    // 跨域图片若没有 CORS 授权，浏览器禁止读取像素；保留原图而不破坏设计器。
                    const context = canvas.getContext("2d");
                    canvas.width = Math.max(1, image.naturalWidth);
                    canvas.height = Math.max(1, image.naturalHeight);
                    context.drawImage(image, 0, 0);
                }
            };
            image.src = source;
        }
    },
    loadWorkspaceLayout: function (key) {
        try {
            const value = window.localStorage.getItem(key);
            return value ? JSON.parse(value) : null;
        } catch (_) {
            return null;
        }
    },
    saveWorkspaceLayout: function (key, value) {
        try {
            window.localStorage.setItem(key, JSON.stringify(value));
        } catch (_) {
            // 隐私模式或存储配额异常不应中断设计器操作。
        }
    },
    wireScriptEditor: function (editor, gutter) {
        if (!editor || editor.dataset.artsReportScriptWired === "true") return;
        editor.dataset.artsReportScriptWired = "true";
        editor.addEventListener("scroll", () => {
            if (gutter) gutter.scrollTop = editor.scrollTop;
        });
        editor.addEventListener("keydown", event => {
            if (event.key !== "Tab" || event.ctrlKey || event.altKey || event.metaKey) return;
            event.preventDefault();
            const start = editor.selectionStart ?? 0;
            const end = editor.selectionEnd ?? start;
            const indent = "    ";
            editor.value = editor.value.slice(0, start) + indent + editor.value.slice(end);
            editor.selectionStart = editor.selectionEnd = start + indent.length;
            editor.dispatchEvent(new Event("input", { bubbles: true }));
        });
    },
    focusScriptRange: function (editor, gutter, start, length, line) {
        if (!editor) return;
        const max = editor.value.length;
        const safeStart = Math.max(0, Math.min(max, Number(start) || 0));
        const safeEnd = Math.max(safeStart, Math.min(max, safeStart + Math.max(0, Number(length) || 0)));
        editor.focus();
        editor.setSelectionRange(safeStart, safeEnd);
        const computed = typeof getComputedStyle === "function" ? parseFloat(getComputedStyle(editor).lineHeight) : NaN;
        const lineHeight = Number.isFinite(computed) && computed > 0 ? computed : 20;
        const targetTop = Math.max(0, ((Number(line) || 1) - 3) * lineHeight);
        editor.scrollTop = targetTop;
        if (gutter) gutter.scrollTop = editor.scrollTop;
    }
};

// 在画布阻止默认键盘行为前转发到已有命令，文件选择仍由本次用户手势触发。
if (typeof document !== "undefined" && document.addEventListener) {
    // Ctrl + 滚轮在画布上只改变报表比例，普通滚动及画布外的浏览器缩放保持原行为。
    document.addEventListener("wheel", event => {
        if (!event.ctrlKey) return;
        const canvas = event.target?.closest?.(".designer-root .canvas-host");
        if (!canvas) return;
        event.preventDefault();
        if (!event.deltaY) return;
        const direction = event.deltaY < 0 ? "in" : "out";
        canvas.closest(".canvas-workbench")?.querySelector(`[data-canvas-zoom="${direction}"]`)?.click();
    }, { capture: true, passive: false });

    document.addEventListener("keydown", event => {
        // .NET 8 的 KeyboardEventArgs 不含 isComposing。让输入法独占选词按键，保留浏览器默认输入。
        if (event.isComposing) {
            if (event.target?.closest?.(".designer-root")) event.stopPropagation();
            return;
        }
        if (event.defaultPrevented || event.altKey) return;
        // 普通文本由画布接收 Enter 提交，避免浏览器同步插入额外行。Shift+Enter 保留原生换行。
        if (event.key === "Enter" && !event.shiftKey && event.target?.matches?.("textarea.component-inline-editor")) {
            event.preventDefault();
            return;
        }
        const shortcut = event.ctrlKey || event.metaKey;
        const key = event.key.toLowerCase();
        const editing = event.target?.closest?.("input,textarea,select,[contenteditable]");
        let command;
        if (shortcut && key === "s") command = event.shiftKey ? "save-as" : "save";
        else if (shortcut && !event.shiftKey && key === "o") command = "open";
        else if (!shortcut && !event.shiftKey && key === "f5") command = "preview";
        else if (!shortcut && key === "escape" && !editing) command = "back";
        // 使用功能区或属性按钮后焦点不在画布。保留输入框的原生撤销以及画布自身的命令处理。
        else if (shortcut && !editing && event.target?.closest?.(".designer-root") &&
            !event.target.closest(".canvas-host") && (key === "z" || key === "y")) {
            command = key === "z" && !event.shiftKey ? "undo" : "redo";
        }
        if (!command) return;

        const root = document.querySelector(".designer-root");
        if (!root) return;
        if (document.querySelector("dialog[open], [aria-modal=true]")) {
            // 对话框中不触发底层预览，也不要让 F5 刷新整个设计器、丢失未应用的输入。
            if (command === "preview") event.preventDefault();
            return;
        }
        let target = root.querySelector('[data-designer-command="' + command + '"]');
        if (!target && command === "back" && !event.target?.closest?.(".palette-panel, .canvas-host")) {
            target = root.querySelector('[data-designer-command="cancel-insert"]');
        }
        if (!target) return;
        event.preventDefault();
        // 一次 Esc 只退出最上层操作，不能让同一按键继续冒泡并清掉底层选区。
        if (command === "back") event.stopPropagation?.();
        if (event.repeat || root.inert || root.dataset.busy === "true" || target.disabled) return;
        // 模拟鼠标点工具栏时的提交顺序。否则输入框的 change 与画布的失焦提交晚于保存。
        if (event.target?.matches?.("input,textarea,select,[contenteditable]")) event.target.blur();
        target.click();
    }, true);
}
