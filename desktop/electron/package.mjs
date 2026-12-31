import {cpSync, copyFileSync, constants, mkdirSync, readFileSync, readdirSync, writeFileSync} from 'node:fs'
import {join} from 'node:path'
import {flipFuses, FuseVersion, FuseV1Options, getCurrentFuseWire, FuseState} from '@electron/fuses'

const root = process.argv[2]
const distribution = join(import.meta.dirname, 'node_modules/electron/dist')
const manifest = JSON.parse(readFileSync(join(import.meta.dirname, 'package.json'), 'utf8'))
if (readFileSync(join(distribution, 'version'), 'utf8').trim() !== manifest.devDependencies.electron)
    throw Error('The Electron runtime does not match the pinned build dependency.')

// Package only the vendor runtime, its notices and the three reviewed scripts.
// The separately published sidecar owns the single copy of wwwroot.
const app = join(root, 'resources/app')
mkdirSync(app)
for (const {name} of readdirSync(distribution, {withFileTypes: true})) {
    if (name === 'resources') continue // exclude the development default_app.asar
    const destination = name.replace(/^electron(?=\.exe$|_wer\.dll$)/, 'Studio.Electron')
    cpSync(join(distribution, name), join(root, destination), {recursive: true, force: false, errorOnExist: true})
}
for (const file of ['main.cjs', 'policy.cjs', 'preload.cjs'])
    copyFileSync(join(import.meta.dirname, file), join(app, file), constants.COPYFILE_EXCL)
const {name, productName, version, main} = manifest
writeFileSync(join(app, 'package.json'), JSON.stringify({name, productName, version, main}), {flag: 'wx'})

const exe = join(root, 'Studio.Electron.exe')
const disabled = [FuseV1Options.RunAsNode, FuseV1Options.EnableNodeOptionsEnvironmentVariable,
    FuseV1Options.EnableNodeCliInspectArguments, FuseV1Options.GrantFileProtocolExtraPrivileges]
await flipFuses(exe, {version: FuseVersion.V1, ...Object.fromEntries(disabled.map(key => [key, false]))})
const actual = await getCurrentFuseWire(exe)
if (disabled.some(key => actual[key] !== FuseState.DISABLE)) throw Error('Unable to verify Electron fuse settings.')
