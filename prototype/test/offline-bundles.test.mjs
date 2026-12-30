import assert from 'node:assert/strict';
import {readFileSync} from 'node:fs';
import {test} from 'node:test';
import {runInNewContext} from 'node:vm';

test('the standalone environment preview renders only its six supported pages', () => {
    const html = readFileSync(new URL('../../examples/Studio-Environment-Preview.html', import.meta.url), 'utf8');
    const shell = html.slice(html.indexOf('function renderApp(s)'), html.indexOf('function pageHeading('));
    const pages = ['explorer', 'overview', 'analytics', 'investigations', 'environments', 'settings'];
    const renderers = Object.fromEntries(pages.map(page => [
        'render' + page[0].toUpperCase() + page.slice(1), () => page
    ]));
    const render = runInNewContext(shell + '\nrenderApp', {
        sidebar: () => '', topbar: () => '', ...renderers
    });
    for (const route of [...pages, 'unknown', 'toString', 'constructor', null]) {
        const expected = pages.includes(route) ? route : 'explorer';
        assert.equal(render({route}).match(/<main [^>]*>(.*?)<\/main>/)?.[1], expected);
    }
});

// Both standalone demos ship their own code. Run each up to browser startup,
// with a small initial archive and inert UI hooks.
function loadDemo(file, storage) {
    const html = readFileSync(new URL('../../' + file, import.meta.url), 'utf8');
    const source = html.slice(html.indexOf("'use strict';"), html.indexOf('\nrestoreTicks();'));
    return runInNewContext(`
        'use strict';
        createDemoData = () => [];
        ${source}
        render = setHash = revealSelection = toast = () => {};
        renderExplorer = () => 'explorer';
        renderSettings = () => 'settings';
        restoreTicks();
        ({state, renderRoute, refreshSamples, key: STORAGE_KEY + '.ticks'})
    `, {
        document: {addEventListener() {}, getElementById() {}}, window: {addEventListener() {}},
        localStorage: {getItem: key => storage.get(key), setItem: (key, value) => storage.set(key, value)},
        TextEncoder
    });
}

for (const file of ['Dataverse-Studio-Prototype.html', 'Dataverse-Studio-v4.html']) {
    test(file + ' dispatches known routes and refreshes catalog environments only', () => {
        const storage = new Map();
        const {state, key, renderRoute, refreshSamples} = loadDemo(file, storage);
        assert.equal(renderRoute({route: 'settings'}), 'settings');
        for (const id of ['constructor', '__proto__', 'toString', 'unknown', null]) {
            assert.equal(renderRoute({route: id}), 'explorer');
            state.envId = id;
            refreshSamples();
        }
        assert.equal(state.groups.length, 0);
        assert.equal(storage.size, 0);
        state.envId = 'contoso-prod';
        refreshSamples();
        assert.equal(state.groups.length, 3);
        assert.equal(JSON.parse(storage.get(key))['contoso-prod'], 1);

        storage.set(key, '{"contoso-prod":2,"unknown":3,"__proto__":4}');
        const reloaded = loadDemo(file, storage);
        assert.equal(reloaded.state.groups.length, 6);
        reloaded.refreshSamples();
        const counts = JSON.parse(storage.get(key));
        assert.equal(counts['contoso-prod'], 3);
        assert.equal(counts['contoso-sandbox'], 0);
        assert.equal(Object.hasOwn(counts, 'unknown'), false);
        assert.equal(Object.hasOwn(counts, '__proto__'), false);
    });
}
