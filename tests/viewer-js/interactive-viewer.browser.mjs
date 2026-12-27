import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { createRequire } from 'node:module';
import { after, before, test } from 'node:test';

// 使用安装好的 Playwright 和本机浏览器运行，所有页面都在内存中构造，不访问业务站点。
const { chromium } = createRequire(import.meta.url)('playwright');
const resource = name => readFileSync(new URL('../../src/ArtsReport.Viewer.Web/Interactive/' + name, import.meta.url), 'utf8');
const script = resource('viewer.js');
const styles = resource('viewer.css');
const toolbar = resource('toolbar.html').replace('max="1"', 'max="3"');
let browser;

before(async () => {
    const channel = process.env.ARTSREPORT_BROWSER_CHANNEL || (process.platform === 'win32' ? 'msedge' : undefined);
    browser = await chromium.launch({ headless: true, channel });
});
after(async () => { await browser?.close(); });

function viewer() {
    const sections = [
        '<div class="report-component">İ <b>Rep</b>ort reports. REPORT <a href="#bookmark-名[]&amp;&quot;">内链</a></div>',
        '<div class="report-component">Re</div><div class="report-component">port</div>' +
        '<div class="report-component" data-bookmark="名[]&amp;&quot;" id="bookmark-名[]&amp;&quot;" style="margin-top:640px">同名</div>',
        '<table class="report-component"><tr><td>report</td><td>页尾</td></tr></table>' +
        '<div class="report-component" data-bookmark="名[]&amp;&quot;" id="bookmark-名[]&amp;&quot;" style="margin-top:500px">[.*$] 报表</div>' +
        '<svg class="report-component"><text x="0" y="12">销售</text></svg>'
    ].map((html, index) => '<section class="report-page" id="page-' + (index + 1) +
        '" style="width:' + (index === 1 ? 1200 : 800) + 'px;height:1000px">' + html + '</section>').join('');
    return '<div class="ar-shell" data-ar-viewer="interactive">' + toolbar +
        '<div class="ar-workspace">' +
        '<aside id="ar-outline" class="ar-outline">' +
        '<a data-ar-page="3" data-ar-top="130" href="#bookmark-名[]&amp;&quot;">第三页</a>' +
        '<a data-ar-page="2" data-ar-top="100" href="#page-2">第二页中部</a></aside>' +
        '<main class="ar-viewport" id="ar-viewport"><div class="ar-pages-stage" id="ar-stage">' +
        sections + '</div></main></div></div><script>' + script + '</script>';
}

async function setup(t, count = 1) {
    const page = await browser.newPage({ viewport: { width: 1050, height: 760 } });
    const errors = [];
    page.on('pageerror', error => errors.push(error.message));
    t.after(async () => {
        await page.close();
        assert.deepEqual(errors, []);
    });
    page.setDefaultTimeout(10000);
    await page.setContent('<!doctype html><html><head><meta charset="utf-8"><style>body{margin:0}.report-page{overflow:hidden}' +
        styles + '</style></head><body>' + viewer().repeat(count) + '</body></html>');
    return page;
}

test('断打设置只提交当前定位字段，恢复整单独立提交，预览不自动打印或导出', async t => {
    const page = await setup(t, 2);
    await page.evaluate(() => {
        window.submissions = [];
        window.outputs = [];
        window.print = () => window.outputs.push('print');
        window.open = url => window.outputs.push(url);
        document.addEventListener('submit', event => {
            event.preventDefault();
            window.submissions.push(Object.fromEntries(new FormData(event.target)));
        });
    });
    const view = page.locator('.ar-shell').first();
    const form = view.locator('#ar-continuation');
    await form.locator('summary').click();
    const input = name => form.locator('[name="ar-continuation.' + name + '"]');
    await input('row').fill('4');
    await input('skip').fill('7');
    await input('height').fill('5.5');
    await input('top').fill('12');
    await form.locator('button').click();
    await input('mode').selectOption('offset');
    assert.equal(await input('row').isVisible(), false);
    assert.equal(await input('height').isDisabled(), true);
    assert.equal(await page.locator('.ar-shell').last().locator('#ar-continuation-mode').inputValue(), 'row');
    await input('top').fill('25.25');
    await form.locator('button').click();
    await input('top').fill('');
    await view.locator('#ar-restore button').click();
    const fields = { 'ar-continuation.action': 'preview', 'ar-continuation.skip': '7' };
    assert.deepEqual(await page.evaluate(() => window.submissions), [
        { ...fields, 'ar-continuation.mode': 'row', 'ar-continuation.row': '4', 'ar-continuation.height': '5.5', 'ar-continuation.top': '12' },
        { ...fields, 'ar-continuation.mode': 'offset', 'ar-continuation.top': '25.25' },
        { 'ar-continuation.action': 'restore' },
    ]);
    assert.deepEqual(await page.evaluate(() => window.outputs), []);
    await view.locator('#ar-print').click();
    assert.deepEqual(await page.evaluate(() => window.outputs), ['print']);
});

test('跨样式路径、区分大小写、全字、单页及键盘定位，清空后保持原文', async t => {
    const page = await setup(t);
    const stage = page.locator('#ar-stage');
    const search = page.locator('#ar-search');
    const number = page.locator('#ar-page-input');
    const status = page.locator('#ar-search-status');
    const original = await stage.textContent();
    await page.click('#ar-single');
    await search.fill('report');
    assert.equal(await status.textContent(), '1/4');
    assert.equal(await page.locator('.ar-hit-active').count(), 2);
    await page.check('#ar-whole-word');
    assert.equal(await status.textContent(), '1/3');
    await page.check('#ar-match-case');
    assert.equal(await status.textContent(), '1/1');
    assert.equal(await number.inputValue(), '3');
    assert.equal(await page.locator('#page-1').isVisible(), false);
    await page.uncheck('#ar-match-case');
    await search.press('Shift+Enter');
    assert.equal(await status.textContent(), '3/3');
    assert.equal(await number.inputValue(), '3');
    await search.press('Enter');
    assert.equal(await number.inputValue(), '1');
    await search.fill('report页尾');
    assert.equal(await status.textContent(), '0/0');
    await search.fill('[.*$]');
    assert.equal(await status.textContent(), '1/1');
    await search.fill('销售');
    assert.equal(await page.locator('svg tspan.ar-hit-active').textContent(), '销售');
    await search.press('Escape');
    assert.equal(await status.textContent(), '');
    assert.equal(await stage.textContent(), original);
    assert.equal(await page.locator('.ar-hit').count(), 0);
});

test('目录按物理页定位重复书签，无书签用毫米偏移，内链和滚动更新翻页状态', async t => {
    const page = await setup(t);
    const number = page.locator('#ar-page-input');
    await page.click('#page-1 a');
    assert.equal(await number.inputValue(), '2');
    await page.click('#ar-next');
    assert.equal(await number.inputValue(), '3');
    await page.click('#ar-first');
    await page.click('#ar-outline a:first-child');
    assert.equal(await number.inputValue(), '3');
    assert.equal(await page.locator('#ar-last').isDisabled(), true);
    await page.click('#ar-outline a:nth-child(2)');
    assert.equal(await number.inputValue(), '2');
    const offset = await page.locator('#page-2').evaluate(page =>
        page.closest('main').getBoundingClientRect().top + 16 - page.getBoundingClientRect().top);
    assert.ok(Math.abs(offset - 96 * 100 / 25.4) < 1);
    await page.locator('#ar-viewport').evaluate(view => { view.scrollTop = 0; });
    await page.waitForFunction(() => document.querySelector('#ar-page-input').value === '1');
    await page.click('#ar-next');
    assert.equal(await number.inputValue(), '2');
});

test('连续模式适宽、单页适应不同纸张、窗口重算与打印恢复全部页面', async t => {
    const page = await setup(t);
    const geometry = () => page.locator('#ar-viewport').evaluate(view => ({
        width: view.clientWidth, height: view.clientHeight, fullWidth: view.scrollWidth,
        rect: view.querySelector('.ar-current').getBoundingClientRect().toJSON()
    }));
    await page.click('#ar-fit-width');
    let size = await geometry();
    assert.equal(size.width, size.fullWidth);
    await page.click('#ar-single');
    size = await geometry();
    assert.ok(Math.abs(size.rect.width - size.width + 32) < 2);
    await page.click('#ar-next');
    size = await geometry();
    assert.ok(Math.abs(size.rect.width - size.width + 32) < 2);
    await page.click('#ar-fit-page');
    size = await geometry();
    assert.ok(size.rect.height <= size.height - 31 && size.rect.width <= size.width - 31);
    await page.setViewportSize({ width: 750, height: 620 });
    await page.waitForFunction(() => {
        const view = document.querySelector('#ar-viewport');
        return view.scrollWidth <= view.clientWidth && view.scrollHeight <= view.clientHeight;
    });
    await page.emulateMedia({ media: 'print' });
    assert.equal(await page.locator('.report-page:visible').count(), 3);
    assert.equal(await page.locator('.ar-toolbar').isVisible(), false);
    assert.equal((await page.locator('#page-2').boundingBox()).width, 1200);
});

test('两个查看器的命中标记、页码和目录开关相互独立', async t => {
    const page = await setup(t, 2);
    const first = page.locator('.ar-shell').first();
    const second = page.locator('.ar-shell').last();
    await first.locator('#ar-search').fill('report');
    await second.locator('#ar-search').fill('报表');
    await second.locator('#ar-toggle-outline').click();
    assert.equal(await first.locator('#ar-search-status').textContent(), '1/4');
    assert.equal(await first.locator('.ar-hit').count(), 5);
    assert.equal(await first.locator('#ar-page-input').inputValue(), '1');
    assert.equal(await second.locator('#ar-page-input').inputValue(), '3');
    assert.equal(await first.locator('#ar-outline').isVisible(), true);
    assert.equal(await second.locator('#ar-outline').isVisible(), false);
});

test('手动缩放保持页内阅读位置，切换到整页后回到当前纸张顶部', async t => {
    const page = await setup(t);
    const view = page.locator('#ar-viewport');
    await view.evaluate(element => { element.scrollTop = 200; });
    await page.click('#ar-zoom-in');
    assert.ok(Math.abs(await view.evaluate(element => element.scrollTop) - 220) <= 1);
    await page.click('#ar-fit-page');
    assert.equal(await view.evaluate(element => element.scrollTop), 0);
    await page.click('#ar-next');
    assert.equal(await page.locator('#ar-page-input').inputValue(), '2');
    const offset = await view.evaluate(element =>
        element.querySelector('.ar-current').getBoundingClientRect().top - element.getBoundingClientRect().top);
    assert.ok(Math.abs(offset - 16) <= 1);
});

test('明细键盘和鼠标导航只提交当前命令，返回后恢复来源物理页', async t => {
    const page = await setup(t);
    const body = viewer().replace('id="ar-navigation"', 'id="ar-navigation" data-start-page="2"')
        .replace('id="ar-back"', 'id="ar-back" data-ar-detail="back-token"')
        .replace('>同名</div>', ' role="button" tabindex="0" data-ar-detail="row-token">同名</div>');
    await page.setContent('<style>body{margin:0}' + styles + '</style>' + body);
    await page.evaluate(() => {
        window.clicks = [];
        document.querySelector('#ar-navigation').addEventListener('submit', event => {
            event.preventDefault();
            window.clicks.push([event.target.method, ...new FormData(event.target).entries()]);
        });
    });
    assert.equal(await page.inputValue('#ar-page-input'), '2');
    const row = page.locator('[data-ar-detail="row-token"]');
    await row.press('Enter');
    await row.press('Space');
    await page.fill('#ar-search', '同名');
    await page.click('mark.ar-hit');
    await page.click('#ar-back');
    const commands = await page.evaluate(() => window.clicks);
    assert.deepEqual(commands, ['row-token', 'row-token', 'row-token', 'back-token']
        .map(value => ['post', ['ar-command', value]]));
});

test('嵌套组折叠保留汇总，同页后续带上移，查找自动展开且打印恢复', async t => {
    const page = await setup(t);
    const band = (kind, top, text, level) =>
        '<div data-ar-band="' + kind + '" class="report-band" style="position:absolute;left:32px;top:' + top + 'px;width:640px;height:30px"' +
        (level === undefined ? '' : ' data-ar-level="' + level + '"') + '><div class="report-component">' + text + '</div></div>';
    const content = [
        band('GroupHeader', 10, '地区', 0), band('GroupHeader', 40, '城市', 1), band('Data', 70, '订单01'),
        band('Child', 100, '订单项'), band('GroupFooter', 130, '城市小计'), band('GroupFooter', 160, '地区小计'),
        band('GroupHeader', 190, '下一个地区', 0), band('Data', 220, '订单02'), band('PageFooter', 700, '固定页脚')
    ].join('');
    await page.setContent('<style>body{margin:0}.report-page{position:relative}' + styles + '</style>' +
        viewer().replace('<div class="report-component">İ', content + '<div class="report-component">İ'));
    const toggles = page.locator('#page-1 .ar-fold');
    const footer = page.getByText('固定页脚', { exact: true });
    const next = page.getByText('下一个地区', { exact: true });
    const before = (await next.boundingBox()).y;
    const footerY = (await footer.boundingBox()).y;
    await toggles.nth(1).click();
    assert.equal(await page.getByText('订单01').isVisible(), false);
    assert.equal(await page.getByText('城市小计').isVisible(), true);
    assert.equal((await next.boundingBox()).y, before - 60);
    await toggles.nth(0).click();
    assert.equal(await page.getByText('城市小计').isVisible(), false);
    assert.equal(await page.getByText('地区小计').isVisible(), true);
    assert.equal((await next.boundingBox()).y, before - 120);
    assert.equal((await footer.boundingBox()).y, footerY);
    await page.fill('#ar-search', '订单01');
    assert.equal(await page.locator('mark.ar-hit').isVisible(), true);
    assert.equal(await toggles.nth(1).getAttribute('aria-expanded'), 'true');
    await toggles.nth(0).click();
    await page.emulateMedia({ media: 'print' });
    assert.equal(await page.locator('mark.ar-hit').isVisible(), true);
    assert.equal(await toggles.nth(0).isVisible(), false);
    assert.equal(await next.evaluate(element => getComputedStyle(element.parentElement).transform), 'none');
});
