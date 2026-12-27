(function () {
    "use strict";

    const instances = new WeakMap();

    function normalizeDiagnostics(issues, docLength) {
        if (!Array.isArray(issues)) return [];
        const result = [];
        for (const issue of issues) {
            if (!issue) continue;
            const rawFrom = Number(issue.startOffset ?? issue.StartOffset ?? 0);
            const rawTo = Number(issue.endOffset ?? issue.EndOffset ?? rawFrom);
            const from = Math.max(0, Math.min(docLength, Number.isFinite(rawFrom) ? rawFrom : 0));
            const to = Math.max(from, Math.min(docLength, Number.isFinite(rawTo) ? Math.max(rawTo, from + (docLength > from ? 1 : 0)) : from));
            const code = String(issue.code ?? issue.Code ?? "CS");
            const message = String(issue.message ?? issue.Message ?? "语法错误");
            result.push({
                from,
                to,
                severity: "error",
                source: code,
                message: `[${code}] ${message}`
            });
        }
        return result;
    }

    function createInfoRenderer(documentation, detail) {
        if (!documentation && !detail) return null;
        return () => {
            const box = document.createElement("div");
            box.className = "cm-arts-completion-info";
            if (detail) {
                const sig = document.createElement("div");
                sig.className = "cm-arts-completion-sig";
                sig.textContent = detail;
                box.appendChild(sig);
            }
            if (documentation) {
                const doc = document.createElement("div");
                doc.className = "cm-arts-completion-doc";
                doc.textContent = documentation;
                box.appendChild(doc);
            }
            return box;
        };
    }

    function shouldAutoRequest(context) {
        if (context.explicit) return true;
        const pos = context.pos;
        if (pos <= 0) return false;
        const sliceStart = Math.max(0, pos - 2);
        const tail = context.state.sliceDoc(sliceStart, pos);
        if (tail.endsWith(".") || tail.endsWith('"')) return true;
        return /[A-Za-z0-9_\u4e00-\u9fa5]$/.test(tail);
    }

    function createCompletionSource(cm, dotNetRef) {
        return async function (context) {
            if (!dotNetRef || !shouldAutoRequest(context)) return null;
            const docText = context.state.doc.toString();
            let response;
            try {
                response = await dotNetRef.invokeMethodAsync(
                    "RequestCompletionsAsync",
                    docText,
                    context.pos,
                    Boolean(context.explicit)
                );
            } catch {
                return null;
            }
            if (!response || !Array.isArray(response.items) || response.items.length === 0) return null;
            const from = Math.max(0, Math.min(context.state.doc.length, Number(response.replaceStart ?? context.pos)));
            const to = Math.max(from, Math.min(context.state.doc.length, Number(response.replaceEnd ?? context.pos)));

            return {
                from,
                to,
                filter: false,
                options: response.items.map(item => {
                    const insertText = item.insertText || item.label || "";
                    const cursorDelta = Number(item.cursorOffsetDelta || 0);
                    const triggerNext = Boolean(item.triggerNextCompletion);
                    return {
                        label: item.label || insertText,
                        type: item.kind || "text",
                        detail: item.detail || "",
                        boost: Number(item.boost || 0),
                        info: createInfoRenderer(item.documentation, item.detail),
                        apply: (view, _completion, applyFrom, applyTo) => {
                            const anchor = Math.max(applyFrom, Math.min(applyFrom + insertText.length, applyFrom + insertText.length + cursorDelta));
                            view.dispatch({
                                changes: { from: applyFrom, to: applyTo, insert: insertText },
                                selection: { anchor }
                            });
                            if (triggerNext && typeof cm.startCompletion === "function") {
                                setTimeout(() => {
                                    try { cm.startCompletion(view); } catch { /* 编辑器已卸载时忽略。 */ }
                                }, 0);
                            }
                        }
                    };
                })
            };
        };
    }

    function createHoverSource(cm, dotNetRef) {
        if (!dotNetRef || typeof cm.hoverTooltip !== "function") return [];
        return [
            cm.hoverTooltip(async (view, pos) => {
                const docText = view.state.doc.toString();
                let hover;
                try {
                    hover = await dotNetRef.invokeMethodAsync("RequestHoverAsync", docText, pos);
                } catch {
                    return null;
                }
                if (!hover || !hover.title) return null;
                const start = Math.max(0, Math.min(docText.length, Number(hover.startOffset ?? pos)));
                const end = Math.max(start, Math.min(docText.length, Number(hover.endOffset ?? pos)));
                return {
                    pos: start,
                    end,
                    above: true,
                    create() {
                        const dom = document.createElement("div");
                        dom.className = "cm-arts-hover-card";
                        const title = document.createElement("div");
                        title.className = "cm-arts-hover-title";
                        title.textContent = hover.title;
                        dom.appendChild(title);
                        if (hover.detail) {
                            const detail = document.createElement("div");
                            detail.className = "cm-arts-hover-detail";
                            detail.textContent = hover.detail;
                            dom.appendChild(detail);
                        }
                        if (hover.documentation) {
                            const doc = document.createElement("div");
                            doc.className = "cm-arts-hover-doc";
                            doc.textContent = hover.documentation;
                            dom.appendChild(doc);
                        }
                        return { dom };
                    }
                };
            }, { hideOnChange: true })
        ];
    }

    function createTheme(cm) {
        return cm.EditorView.theme({
            "&": {
                height: "100%",
                fontSize: "13px",
                backgroundColor: "#ffffff",
                color: "#0f172a"
            },
            ".cm-scroller": {
                overflow: "auto",
                fontFamily: "Consolas, 'Cascadia Mono', 'Courier New', monospace",
                lineHeight: "20px"
            },
            ".cm-gutters": {
                backgroundColor: "#f3f6fa",
                color: "#64748b",
                borderRight: "1px solid #dde5ef"
            },
            ".cm-activeLineGutter": {
                backgroundColor: "#e6effa",
                color: "#155cb4",
                fontWeight: "600"
            },
            ".cm-activeLine": {
                backgroundColor: "#f5f9ff"
            },
            ".cm-content": {
                padding: "8px 0"
            },
            ".cm-line": {
                padding: "0 12px"
            },
            ".cm-tooltip": {
                border: "1px solid #c5d3e3",
                borderRadius: "4px",
                backgroundColor: "#ffffff",
                boxShadow: "0 6px 18px rgba(15, 23, 42, 0.14)",
                zIndex: "60"
            },
            ".cm-tooltip-autocomplete": {
                fontFamily: "'Segoe UI', 'Microsoft YaHei UI', sans-serif",
                fontSize: "12px"
            },
            ".cm-tooltip-autocomplete > ul": {
                maxHeight: "240px",
                minWidth: "240px"
            },
            ".cm-tooltip-autocomplete > ul > li[aria-selected]": {
                backgroundColor: "#e6f0fc",
                color: "#0f172a"
            },
            ".cm-completionLabel": {
                fontFamily: "Consolas, 'Cascadia Mono', monospace",
                fontWeight: "600"
            },
            ".cm-completionDetail": {
                marginLeft: "10px",
                color: "#64748b",
                fontStyle: "normal",
                fontSize: "11px"
            }
        });
    }

    function flushPendingChange(record) {
        if (!record || !record.dirty) return;
        if (record.timer) {
            clearTimeout(record.timer);
            record.timer = null;
        }
        record.dirty = false;
        const text = record.view.state.doc.toString();
        record.lastSentText = text;
        if (record.dotNetRef) {
            record.dotNetRef.invokeMethodAsync("OnEditorContentChangedAsync", text).catch(() => {});
        }
    }

    function mount(container, dotNetRef, initialCode, placeholderText, initialDiagnostics) {
        if (!container) return { mode: "none" };
        dispose(container);

        const cm = window.ArtsReportCodeMirror;
        if (!cm || typeof cm.EditorView !== "function" || typeof cm.EditorState?.create !== "function") {
            return { mode: "fallback" };
        }

        container.innerHTML = "";
        const record = {
            view: null,
            dotNetRef,
            applyingExternal: false,
            dirty: false,
            timer: null,
            lastSentText: initialCode || ""
        };

        const completionKey = [
            {
                key: "Ctrl-Space",
                mac: "Cmd-Space",
                run: view => cm.startCompletion(view)
            },
            {
                key: "Alt-/",
                run: view => cm.startCompletion(view)
            }
        ];

        const extensions = [
            cm.lineNumbers(),
            cm.highlightActiveLineGutter(),
            cm.highlightActiveLine(),
            cm.history(),
            cm.foldGutter(),
            cm.drawSelection(),
            cm.indentOnInput(),
            cm.indentUnit.of("    "),
            cm.bracketMatching(),
            cm.closeBrackets(),
            cm.highlightSelectionMatches(),
            cm.lintGutter(),
            cm.csharpLanguage,
            cm.syntaxHighlighting(cm.csharpHighlightStyle),
            createTheme(cm),
            cm.autocompletion({
                override: [createCompletionSource(cm, dotNetRef)],
                activateOnTyping: true,
                maxRenderedOptions: 40,
                icons: true
            }),
            ...createHoverSource(cm, dotNetRef),
            cm.keymap.of([
                ...completionKey,
                ...cm.closeBracketsKeymap,
                ...cm.completionKeymap,
                ...cm.defaultKeymap,
                ...cm.searchKeymap,
                ...cm.historyKeymap,
                ...cm.foldKeymap,
                cm.indentWithTab
            ]),
            cm.EditorView.updateListener.of(update => {
                if (!update.docChanged || record.applyingExternal) return;
                record.dirty = true;
                if (record.timer) clearTimeout(record.timer);
                record.timer = setTimeout(() => flushPendingChange(record), 120);
            }),
            cm.EditorView.domEventHandlers({
                blur: () => {
                    flushPendingChange(record);
                }
            })
        ];

        if (placeholderText && typeof cm.placeholder === "function") {
            extensions.push(cm.placeholder(placeholderText));
        }

        const state = cm.EditorState.create({
            doc: initialCode || "",
            extensions
        });

        const view = new cm.EditorView({ state, parent: container });
        record.view = view;
        instances.set(container, record);

        if (Array.isArray(initialDiagnostics) && initialDiagnostics.length > 0) {
            setDiagnostics(container, initialDiagnostics);
        }

        return { mode: "codemirror" };
    }

    function setValue(container, nextCode) {
        const record = instances.get(container);
        if (!record || !record.view) return false;
        const normalized = nextCode || "";
        const current = record.view.state.doc.toString();
        if (current === normalized) return true;
        if (record.dirty && normalized === record.lastSentText) return true;

        if (record.timer) {
            clearTimeout(record.timer);
            record.timer = null;
        }
        record.dirty = false;
        record.applyingExternal = true;
        try {
            record.view.dispatch({
                changes: { from: 0, to: current.length, insert: normalized }
            });
            record.lastSentText = normalized;
        } finally {
            record.applyingExternal = false;
        }
        return true;
    }

    function setDiagnostics(container, issues) {
        const record = instances.get(container);
        const cm = window.ArtsReportCodeMirror;
        if (!record || !record.view || !cm || typeof cm.setDiagnostics !== "function") return false;
        const docLength = record.view.state.doc.length;
        const diagnostics = normalizeDiagnostics(issues, docLength);
        record.view.dispatch(cm.setDiagnostics(record.view.state, diagnostics));
        return true;
    }

    function focusRange(container, start, length) {
        const record = instances.get(container);
        const cm = window.ArtsReportCodeMirror;
        if (!record || !record.view) return false;
        const max = record.view.state.doc.length;
        const safeStart = Math.max(0, Math.min(max, Number(start) || 0));
        const safeEnd = Math.max(safeStart, Math.min(max, safeStart + Math.max(0, Number(length) || 0)));
        record.view.focus();
        const effects = cm?.EditorView?.scrollIntoView
            ? [cm.EditorView.scrollIntoView(safeStart, { y: "center" })]
            : undefined;
        record.view.dispatch({
            selection: { anchor: safeStart, head: safeEnd },
            effects
        });
        return true;
    }

    function triggerCompletion(container) {
        const record = instances.get(container);
        const cm = window.ArtsReportCodeMirror;
        if (!record || !record.view || !cm || typeof cm.startCompletion !== "function") return false;
        record.view.focus();
        return Boolean(cm.startCompletion(record.view));
    }

    function flush(container) {
        const record = instances.get(container);
        flushPendingChange(record);
    }

    function dispose(container) {
        const record = instances.get(container);
        if (!record) return;
        flushPendingChange(record);
        if (record.timer) {
            clearTimeout(record.timer);
            record.timer = null;
        }
        if (record.view && typeof record.view.destroy === "function") {
            record.view.destroy();
        }
        instances.delete(container);
    }

    window.artsReportScriptEditor = {
        mount,
        setValue,
        setDiagnostics,
        focusRange,
        triggerCompletion,
        flush,
        dispose,
        normalizeDiagnostics
    };
})();
