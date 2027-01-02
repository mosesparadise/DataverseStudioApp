import {test} from 'node:test'
import {readdir} from 'node:fs/promises'
import {fileURLToPath} from 'node:url'
import {chromium} from 'playwright'
import auditAdministration from '../../src/Studio.Client/test/audit-admin-flow.js'

test('administrator and delegated manager use the portal without reading investigation data', async () => {
    const origin = 'https://studio.test/'
    const dist = new URL('../../src/Studio.Client/dist/',import.meta.url)
    const files = new Map([[origin, fileURLToPath(new URL('index.html',dist))]])
    for (const file of await readdir(new URL('assets/',dist))) {
        if (/^[\w-]+\.(css|js)$/.test(file))
            files.set(origin + 'assets/' + file, fileURLToPath(new URL('assets/' + file,dist)))
    }
    const browser = await chromium.launch()
    try {
        const page = await browser.newPage({serviceWorkers: 'block'})
        await page.route('**/*', route => {
            const path = files.get(route.request().url())
            return path ? route.fulfill({path}) : route.abort()
        })
        await auditAdministration(page,origin)
    } finally {
        await browser.close()
    }
})
