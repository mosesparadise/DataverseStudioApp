// Build a portable single file. Node is used only to assemble the local assets.
import {readFileSync, writeFileSync} from 'node:fs';
import {fileURLToPath} from 'node:url';
import {Script} from 'node:vm';

const read = name => readFileSync(new URL(name, import.meta.url), 'utf8');
const join = (parts, extension) => parts.map(part => read('src/' + part + '.' + extension)).join('\n');
const styles = join(['base', 'analytics', 'environments', 'studio', 'library', 'workspace'], 'css');
const fixtures = JSON.parse(read('../examples/trace-cases.json')).cases.map(({id, title, rows}) => ({id, title, rows}));
const js = "'use strict';\nconst contractCases=" + JSON.stringify(fixtures) + ";\n" +
    join(['core', 'data', 'icons', 'shell', 'analytics', 'environments', 'explorer', 'workflows', 'library', 'views', 'compare', 'app'], 'js');
const program = '(() => {\n' + js + '\n})();';
new Script(program, {filename: 'studio.js'});
const output = read('src/index.html')
    .replace('/*STYLES*/', () => styles)
    .replace('/*PROGRAM*/', () => program.replace(/<\/script/gi, '<\\/script'));
const dest = fileURLToPath(new URL('../Dataverse-Studio-v4.html', import.meta.url));
writeFileSync(dest, output);
console.log('Built', dest, Buffer.byteLength(output), 'bytes');
