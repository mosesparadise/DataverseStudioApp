// All desktop hosts use the same locked React, Vite and TypeScript installation.
import {execFileSync} from 'node:child_process'
import {fileURLToPath} from 'node:url'
import {join} from 'node:path'
import {build} from '../../src/Studio.Client/node_modules/vite/dist/node/index.js'

const root = fileURLToPath(new URL('.', import.meta.url))
const modules = join(root, '../../src/Studio.Client/node_modules')
execFileSync(process.execPath, [join(modules, 'typescript/bin/tsc'), '-p', root], {stdio: 'inherit'})
await build({
    root,
    base: './',
    configFile: false,
    publicDir: false,
    // Keep the shared breakpoints when an investigator chooses CSS zoom.
    // Only the desktop stylesheet changes. Height and reduced-motion queries stay viewport based.
    css: {postcss: {plugins: [{
        postcssPlugin: 'studio-desktop-width',
        Rule(rule) {
            // Exclude unused selectors belonging to the web app and the old design reference.
            const selectors = rule.selectors.filter(selector => !/\.(demo-chip|dashed-sample|app-managed)\b/.test(selector))
            if (!selectors.length) rule.remove()
            else if (selectors.length !== rule.selectors.length) rule.selectors = selectors
        },
        AtRule: {media(rule) {
            if (!rule.params.includes('width:') || rule.params.includes('height:')) return
            rule.name = 'container'
            rule.params = 'studio ' + rule.params
            rule.walkRules(':root', child => {child.selector = '#root'})
        }}
    }]}},
    resolve: {alias: {react: join(modules, 'react'), 'react-dom': join(modules, 'react-dom')}},
    build: {outDir: 'dist', target: 'es2022', sourcemap: false}
})
