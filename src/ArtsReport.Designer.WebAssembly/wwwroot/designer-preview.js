// 仅绑定本次设计器生成的 srcdoc。既不监听跨窗口消息，也不执行模板中的脚本。
const previews = new WeakMap();
const actions = [
    ["data-arts-text-message", "text"],
    ["data-arts-toggle-detail", "toggle"],
    ["data-arts-table-command", "table"],
    ["data-ar-detail", "matrix"],
    ["data-arts-matrix-detail", "matrix"]
];
const selector = actions.map(([name]) => "[" + name + "]").join(",");

// 鼠标手势只移动当前预览图层，既不修改地理坐标也不触发重新排版。打印样式始终恢复原范围。
function observeMaps(doc) {
    const lifetime = new AbortController();
    const options = { signal: lifetime.signal };
    for (const viewport of doc.querySelectorAll(".report-map")) {
        const layer = viewport.querySelector?.(".report-map-layer");
        if (!layer) continue;
        let x = 0, y = 0, zoom = 1, drag, suppressClick = false;
        const draw = () => {
            layer.style.transform = zoom === 1 && x === 0 && y === 0 ? "" :
                "translate(" + x + "px, " + y + "px) scale(" + zoom + ")";
        };
        viewport.addEventListener("wheel", event => {
            if (event.ctrlKey || !event.deltaY) return;
            event.preventDefault();
            const next = Math.max(.5, Math.min(8, zoom * (event.deltaY < 0 ? 1.2 : 1 / 1.2)));
            const rect = viewport.getBoundingClientRect();
            const dx = event.clientX - rect.left, dy = event.clientY - rect.top;
            x = dx - (dx - x) * next / zoom;
            y = dy - (dy - y) * next / zoom;
            zoom = next;
            draw();
        }, { ...options, passive: false });
        viewport.addEventListener("pointerdown", event => {
            if (event.button !== 0 || !event.isPrimary) return;
            suppressClick = false;
            drag = { id: event.pointerId, left: x, top: y, startX: event.clientX, startY: event.clientY };
        }, options);
        viewport.addEventListener("pointermove", event => {
            if (drag?.id !== event.pointerId || !(event.buttons & 1)) return;
            const dx = event.clientX - drag.startX, dy = event.clientY - drag.startY;
            if (!suppressClick && Math.hypot(dx, dy) < 4) return;
            if (!suppressClick) {
                viewport.setPointerCapture(event.pointerId);
                viewport.setAttribute("data-panning", "");
                suppressClick = true;
            }
            x = drag.left + dx;
            y = drag.top + dy;
            draw();
        }, options);
        const release = event => {
            if (drag?.id !== event.pointerId) return;
            drag = null;
            viewport.removeAttribute("data-panning");
        };
        viewport.addEventListener("pointerup", release, options);
        viewport.addEventListener("pointercancel", release, options);
        viewport.addEventListener("lostpointercapture", release, options);
        viewport.addEventListener("click", event => {
            if (!suppressClick || event.detail === 0) return;
            event.preventDefault();
            event.stopPropagation();
            suppressClick = false;
        }, { ...options, capture: true });
        viewport.addEventListener("keydown", event => {
            if (event.key !== "Home") return;
            event.preventDefault();
            x = y = 0;
            zoom = 1;
            draw();
        }, options);
    }
    return () => lifetime.abort();
}

export function attach(frame, receiver) {
    detach(frame);
    let previous, nextScroll, pending, disposeMaps;
    const activate = async event => {
        if (event.type === "keydown" && (event.repeat || (event.key !== "Enter" && event.key !== " "))) return;
        if (previous !== frame.contentDocument) return;
        // srcdoc 会从设计器继承基址。默认的片段导航会在预览框里重新加载设计器，
        // 所以直接按渲染器写入的原始标识定位。目标缺失时也不能离开当前预览。
        const link = event.target.closest?.('a.report-hyperlink[href^="#"]')?.getAttribute("href");
        if (link?.startsWith("#")) {
            event.preventDefault();
            const target = previous.getElementById(link.slice(1));
            if (!pending && target) {
                target.scrollIntoView({ block: "start", inline: "nearest" });
                const offset = Number(event.target.closest?.("a[data-outline-y]")?.getAttribute("data-outline-y"));
                if (Number.isFinite(offset) && offset > 0) frame.contentWindow.scrollBy(0, offset);
            }
            return;
        }
        const element = event.target.closest?.(selector);
        if (!element || pending) return;
        const [name, kind] = actions.find(([attribute]) => element.hasAttribute(attribute));
        event.preventDefault();
        if (kind === "text") {
            window.alert(element.getAttribute(name) + element.innerText);
            return;
        }
        pending = true;
        nextScroll = [frame.contentWindow.scrollX, frame.contentWindow.scrollY];
        try {
            await receiver.invokeMethodAsync("ActivateAsync", kind, element.getAttribute(name));
        } finally {
            pending = false;
        }
    };
    const unbind = () => {
        disposeMaps?.();
        disposeMaps = null;
        previous?.removeEventListener("click", activate);
        previous?.removeEventListener("keydown", activate);
    };
    const bind = () => {
        unbind();
        previous = frame.contentDocument;
        if (!previous || previous.URL !== "about:srcdoc") return;
        previous.addEventListener("click", activate);
        previous.addEventListener("keydown", activate);
        disposeMaps = observeMaps(previous);
        for (const control of previous.querySelectorAll(selector)) control.style.cursor = "pointer";
        if (nextScroll) frame.contentWindow.scrollTo(...nextScroll);
        nextScroll = null;
    };
    frame.addEventListener("load", bind);
    previews.set(frame, () => {
        frame.removeEventListener("load", bind);
        unbind();
    });
    bind();
}

export function printCurrent(frame) {
    const doc = frame.contentDocument;
    if (doc?.URL === "about:srcdoc" && doc.readyState === "complete") frame.contentWindow.print();
}

export function detach(frame) {
    previews.get(frame)?.();
    previews.delete(frame);
}
