(() => {
    'use strict';

    // 每个脚本只绑定紧邻的查看器，查询书签和清理搜索结果都不能越过本实例。
    const shell = document.currentScript.previousElementSibling;
    const control = name => shell.querySelector('#ar-' + name);
    const viewport = control('viewport');
    const stage = control('stage');
    const pages = Array.from(stage.querySelectorAll('.report-page'));
    const pageInput = control('page-input');
    const outline = control('outline');
    const pageById = new Map(pages.map((page, index) => [page.id, index]));
    const total = Math.max(1, pages.length);
    const zoomLabel = control('zoom-label');
    let current = 0, single = false, scale = 1, fit = '';
    let requestedTop = null, scheduled = false;
    let selectedOutline;
    const groups = new WeakMap();

    // 每页保持原有纸张和页脚位置，只在屏幕上收起组内的明细，打印时由样式恢复原排版。
    function prepareGroups(page, template) {
        const stack = [], rows = [];
        for (const band of page.querySelectorAll(':scope > .report-band[data-ar-band]')) {
            const kind = band.dataset.arBand;
            if (['Overlay', 'PageHeader', 'PageFooter', 'ColumnHeader', 'ColumnFooter'].includes(kind)) continue;
            if (kind === 'GroupFooter') stack.pop();
            if (kind === 'GroupHeader') {
                const level = Number(band.dataset.arLevel);
                if (!Number.isInteger(level)) stack.length = 0;
                while (stack.length && stack[stack.length - 1].level >= level) stack.pop();
            } else if (!['Data', 'Child', 'GroupFooter'].includes(kind)) stack.length = 0;
            const row = { band, parents: stack.slice(), top: parseFloat(band.style.top), height: parseFloat(band.style.height) };
            rows.push(row);
            groups.set(band, row);
            if (kind !== 'GroupHeader' || !band.hasAttribute('data-ar-level')) continue;
            const toggle = template.content.firstElementChild.cloneNode(true);
            const group = { level: Number(band.dataset.arLevel), collapsed: false, toggle };
            toggle.style.setProperty('--ar-left', -Math.max(0, parseFloat(band.style.left) || 0) + 'px');
            toggle.addEventListener('click', () => {
                group.collapsed = !group.collapsed;
                updateGroups(rows);
            });
            row.group = group;
            band.append(toggle);
            stack.push(group);
        }
        for (const row of rows) row.rows = rows;
        updateGroups(rows);
    }

    function updateGroups(rows) {
        let lifted = 0, bottom = 0;
        for (const row of rows) {
            const { band, group, parents, top, height } = row;
            if (group) {
                group.toggle.setAttribute('aria-expanded', String(!group.collapsed));
                group.toggle.setAttribute('aria-label', group.collapsed ? '展开分组' : '折叠分组');
                group.toggle.textContent = group.collapsed ? '+' : '−';
            }
            const hidden = parents.some(item => item.collapsed);
            band.classList.toggle('ar-folded', hidden);
            band.classList.toggle('ar-lift', !hidden && lifted > 0);
            band.style.setProperty('--ar-lift', -lifted + 'px');
            // 分栏的多个明细带可能共享同一段高度，不能按带数重复扣除。
            if (hidden) {
                lifted += Math.max(0, top + height - Math.max(top, bottom));
                bottom = Math.max(bottom, top + height);
            }
        }
    }

    const foldTemplate = control('fold-template');
    if (foldTemplate) for (const page of pages) prepareGroups(page, foldTemplate);

    const navigation = control('navigation');
    if (navigation) {
        const submitDetail = event => {
            const button = event.target.closest('[data-ar-detail],a,button');
            if (!button?.dataset.arDetail || event.defaultPrevented) return;
            if (event.type === 'keydown' && (event.repeat || button.tagName === 'BUTTON' ||
                !['Enter', ' '].includes(event.key))) return;
            event.preventDefault();
            // 只提交本次视图的短期标识，目标和行参数由宿主端会话持有。
            navigation.elements.namedItem('ar-command').value = button.dataset.arDetail;
            navigation.requestSubmit();
        };
        shell.addEventListener('click', submitDetail);
        shell.addEventListener('keydown', submitDetail);
    }

    function onClick(name, action) {
        control(name)?.addEventListener('click', action);
    }

    // 翻页、目录、搜索和手动滚动使用相同的物理页状态，避免下一次翻页回到旧位置。
    function selectPage(index) {
        pages[current]?.classList.remove('ar-current');
        current = Math.min(total - 1, Math.max(0, index));
        pages[current]?.classList.add('ar-current');
        pageInput.value = String(current + 1);
        control('first').disabled = control('prev').disabled = current === 0;
        control('last').disabled = control('next').disabled = current === total - 1;
        if (selectedOutline && Number(selectedOutline.dataset.arPage) !== current + 1) {
            selectedOutline.removeAttribute('aria-current');
            selectedOutline = null;
        }
    }

    // 只移动查看器自己的滚动区域，嵌入页面时不带动外围的业务表单。
    function navigate(index, target, topMm = 0) {
        const folded = target?.closest('.ar-folded');
        const row = folded && groups.get(folded);
        if (row) {
            for (const item of row.parents) item.collapsed = false;
            updateGroups(row.rows);
        }
        selectPage(index);
        if (single && fit) applyZoom(scale, fit);
        const page = pages[current];
        if (!page) return;
        const view = viewport.getBoundingClientRect();
        const box = (target || page).getBoundingClientRect();
        const offset = target ? -Math.max(0, (viewport.clientHeight - box.height) / 2)
            : Math.min(topMm * 96 / 25.4 * scale, box.height) - 16;
        viewport.scrollTop += box.top - view.top + offset;
        if (!target) viewport.scrollLeft = 0;
        else if (box.left < view.left || box.right > view.left + viewport.clientWidth) {
            viewport.scrollLeft += box.left - view.left - Math.max(0, (viewport.clientWidth - box.width) / 2);
        }
        // 记录浏览器夹取后的真实位置，末页不足一屏时也保留显式跳转目标。
        requestedTop = viewport.scrollTop;
    }

    function syncScroll() {
        scheduled = false;
        if (single || !pages.length || viewport.scrollTop === requestedTop) return;
        requestedTop = null;
        const reference = viewport.getBoundingClientRect().top + Math.min(100, viewport.clientHeight / 3);
        let low = 0, high = pages.length - 1;
        if (viewport.scrollTop + viewport.clientHeight >= viewport.scrollHeight - 1) low = high;
        // 连续模式按页顶顺序二分，滚动时无需逐页读取整个文档的几何。
        while (low < high) {
            const mid = Math.ceil((low + high) / 2);
            if (pages[mid].getBoundingClientRect().top <= reference) low = mid;
            else high = mid - 1;
        }
        if (low !== current) selectPage(low);
    }

    // 物理页面固定尺寸取自原始布局。连续模式适配最宽/最高页，单页按当前页计算。
    const sizes = zoomLabel ? pages.map(page => {
        // 宿主可能先在隐藏标签页装入报表。优先读取固定像素尺寸，避免首次测量为零。
        if (page.style.width.endsWith('px') && page.style.height.endsWith('px')) {
            return { width: parseFloat(page.style.width), height: parseFloat(page.style.height) };
        }
        return page.getBoundingClientRect();
    }) : [];
    const maximum = sizes.reduce((size, page) => ({
        width: Math.max(size.width, page.width), height: Math.max(size.height, page.height)
    }), { width: 1, height: 1 });

    function applyZoom(value, mode) {
        if (!zoomLabel) return;
        fit = mode;
        const size = single && sizes[current] || maximum;
        if (fit && size.width && size.height) {
            // 视口两侧各留 16px 内边距，向下取整避免舍入后出现水平滚动条。
            value = (viewport.clientWidth - 32) / size.width;
            if (fit === 'page') value = Math.min(value, (viewport.clientHeight - 32) / size.height);
            value = Math.floor(value * 1000) / 1000;
        }
        scale = Math.max(fit ? 0.001 : 0.1, Math.min(4, value));
        stage.style.setProperty('--ar-zoom', String(scale));
        zoomLabel.textContent = Math.round(scale * 1000) / 10 + '%';
        control('fit-width').setAttribute('aria-pressed', String(fit === 'width'));
        control('fit-page').setAttribute('aria-pressed', String(fit === 'page'));
    }

    function zoom(value, mode = '') {
        const page = pages[current];
        if (!page || !zoomLabel) return;
        const before = page.getBoundingClientRect().top;
        const offset = viewport.getBoundingClientRect().top + 16 - before;
        const previous = scale;
        applyZoom(value, mode);
        const after = page.getBoundingClientRect().top;
        // 手动缩放保留本页阅读位置，选择整页时对齐纸张顶端。
        viewport.scrollTop += after - before + offset * (mode === 'page' ? -1 : scale / previous - 1);
        if (mode) viewport.scrollLeft = 0;
        requestedTop = viewport.scrollTop;
    }

    function followLink(event) {
        if (event.defaultPrevented || event.button !== 0 || event.ctrlKey || event.metaKey || event.shiftKey || event.altKey) return;
        const link = event.target.closest('a[href^="#page-"],a[href^="#bookmark-"]');
        if (!link || link.target === '_blank') return;
        const id = link.getAttribute('href').slice(1);
        const hint = Number(link.dataset.arPage) - 1;
        const preferred = pages[hint];
        // 书签值可能有引号、方括号或特殊字符，精确比较属性，禁止拼接动态选择器。
        const target = id.startsWith('bookmark-')
            ? Array.from((preferred || stage).querySelectorAll('[data-bookmark]')).find(element => element.id === id)
            : null;
        const index = preferred ? hint : target ? pages.indexOf(target.closest('.report-page')) : pageById.get(id);
        if (!pages[index]) return;
        event.preventDefault();
        if (preferred) {
            selectedOutline?.removeAttribute('aria-current');
            selectedOutline = link;
            link.setAttribute('aria-current', 'location');
        }
        navigate(index, target, Number(link.dataset.arTop) || 0);
    }

    if (Number(navigation?.dataset.startPage) > 1) navigate(Number(navigation.dataset.startPage) - 1);
    else selectPage(0);
    onClick('first', () => navigate(0));
    onClick('prev', () => navigate(current - 1));
    onClick('next', () => navigate(current + 1));
    onClick('last', () => navigate(total - 1));
    pageInput.addEventListener('change', () => navigate((parseInt(pageInput.value, 10) || 1) - 1));
    onClick('single', () => {
        single = !single;
        stage.classList.toggle('ar-single', single);
        control('single').setAttribute('aria-pressed', String(single));
        if (!single && fit) applyZoom(scale, fit);
        navigate(current);
    });
    viewport.addEventListener('scroll', () => {
        if (!scheduled) {
            scheduled = true;
            requestAnimationFrame(syncScroll);
        }
    }, { passive: true });
    shell.addEventListener('click', followLink);
    onClick('zoom-out', () => zoom(scale - 0.1));
    onClick('zoom-in', () => zoom(scale + 0.1));
    onClick('zoom-reset', () => zoom(1));
    onClick('fit-width', () => zoom(scale, 'width'));
    onClick('fit-page', () => zoom(scale, 'page'));
    if (zoomLabel && typeof ResizeObserver !== 'undefined') {
        new ResizeObserver(() => { if (fit) zoom(scale, fit); }).observe(viewport);
    }
    onClick('toggle-outline', () => {
        outline.hidden = !outline.hidden;
        control('toggle-outline').setAttribute('aria-expanded', String(!outline.hidden));
    });
    const mode = control('continuation-mode');
    if (mode) {
        const height = mode.form.elements.namedItem('ar-continuation.height');
        const row = mode.form.elements.namedItem('ar-continuation.row');
        // 隐藏的定位参数不随表单提交，避免无效旧值挡住另一种起印方式。
        const syncMode = () => {
            const byRow = mode.value === 'row';
            for (const input of [height, row]) {
                input.disabled = !byRow;
                input.closest('label').hidden = !byRow;
            }
            control('continuation-top-label').textContent = byRow ? '首行距纸顶（毫米）' : '起印点距纸顶（毫米）';
        };
        mode.addEventListener('change', syncMode);
        syncMode();
    }
    onClick('print', () => window.print());
    control('export-select')?.addEventListener('change', event => {
        const menu = event.target;
        const endpoint = menu.value;
        menu.value = '';
        if (!endpoint) return;
        let url;
        try { url = new URL(endpoint, document.baseURI); }
        catch { return; }
        if (url.protocol === 'http:' || url.protocol === 'https:') window.open(url.href, '_blank', 'noopener');
    });

    const search = control('search');
    if (!search) return;
    const matchCase = control('match-case');
    const wholeWord = control('whole-word');
    const status = control('search-status');
    let hits = [], active = -1;

    // 对同一段内的文本做一次字面量查找，再把每个命中区间分摊到原样式节点。
    function markText(nodes, pattern, pageIndex) {
        const text = nodes.map(node => node.data).join('');
        const matches = Array.from(text.matchAll(pattern), match => ({
            start: match.index, end: match.index + match[0].length, marks: [], pageIndex
        }));
        if (!matches.length) return;
        let offset = 0, next = 0;
        for (const node of nodes) {
            const end = offset + node.length;
            if (next < matches.length && matches[next].start < end) {
                const fragment = document.createDocumentFragment();
                let written = 0;
                while (next < matches.length && matches[next].start < end) {
                    const hit = matches[next];
                    const left = Math.max(0, hit.start - offset);
                    const right = Math.min(node.length, hit.end - offset);
                    if (written < left) fragment.append(node.data.slice(written, left));
                    const mark = node.parentElement.closest('svg')
                        ? document.createElementNS('http://www.w3.org/2000/svg', 'tspan')
                        : document.createElement('mark');
                    mark.classList.add('ar-hit');
                    mark.textContent = node.data.slice(left, right);
                    fragment.append(mark);
                    hit.marks.push(mark);
                    written = right;
                    if (hit.end > end) break;
                    next++;
                }
                if (written < node.length) fragment.append(node.data.slice(written));
                node.replaceWith(fragment);
            }
            offset = end;
        }
        for (const hit of matches) hits.push(hit);
    }

    function searchPage(page, index, pattern) {
        const walker = document.createTreeWalker(page, NodeFilter.SHOW_ELEMENT | NodeFilter.SHOW_TEXT);
        const groups = [];
        let previous = null;
        while (walker.nextNode()) {
            const node = walker.currentNode;
            if (node.nodeType !== Node.TEXT_NODE) {
                if (node.localName === 'br') previous = null;
                continue;
            }
            if (!node.length || node.parentElement.closest('script,style,title,desc')) continue;
            // 富文本的字体切换不截断词语，组件、表格单元格与不同图形文字之间禁止拼接。
            const group = node.parentElement.closest('td,th,text,.report-component,.report-watermark');
            if (!group) continue;
            if (previous !== group) groups.push([]);
            groups[groups.length - 1].push(node);
            previous = group;
        }
        for (const nodes of groups) markText(nodes, pattern, index);
    }

    function focusHit(index) {
        if (!hits.length) return;
        if (active >= 0) for (const mark of hits[active].marks) mark.classList.remove('ar-hit-active');
        active = (index + hits.length) % hits.length;
        const hit = hits[active];
        for (const mark of hit.marks) mark.classList.add('ar-hit-active');
        status.textContent = (active + 1) + '/' + hits.length;
        navigate(hit.pageIndex, hit.marks[0]);
    }

    function runSearch() {
        const parents = new Set();
        for (const hit of hits) {
            for (const mark of hit.marks) {
                parents.add(mark.parentNode);
                mark.replaceWith(document.createTextNode(mark.textContent));
            }
        }
        for (const parent of parents) parent.normalize();
        hits = [];
        active = -1;
        const query = search.value.trim();
        if (query) {
            // 转义后只匹配字面值。直接用原文上的 Unicode 区间，避免小写转换改变字符长度。
            const literal = query.replace(/[.*+?^\x24{}()|[\]\\]/g, '\\$&');
            const word = '[\\p{L}\\p{M}\\p{N}\\p{Pc}]';
            const source = wholeWord.checked ? '(?<!' + word + ')' + literal + '(?!' + word + ')' : literal;
            const pattern = new RegExp(source, matchCase.checked ? 'gu' : 'giu');
            pages.forEach((page, index) => searchPage(page, index, pattern));
        }
        control('search-prev').disabled = control('search-next').disabled = !hits.length;
        status.textContent = query ? '0/0' : '';
        focusHit(0);
    }

    search.addEventListener('input', event => { if (!event.isComposing) runSearch(); });
    matchCase.addEventListener('change', runSearch);
    wholeWord.addEventListener('change', runSearch);
    search.addEventListener('keydown', event => {
        if (event.isComposing) return;
        if (event.key === 'Escape') {
            event.preventDefault();
            search.value = '';
            runSearch();
        } else if (event.key === 'Enter') {
            event.preventDefault();
            focusHit(active + (event.shiftKey ? -1 : 1));
        }
    });
    onClick('search-prev', () => focusHit(active - 1));
    onClick('search-next', () => focusHit(active + 1));
    runSearch();
})();
