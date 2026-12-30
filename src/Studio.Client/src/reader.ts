import type {DiagnosticLine} from './diagnostics';

export type Match = { line: number; start: number; end: number; index: number };
export type MatchIndex = { hits: Match[]; byLine: Map<number, Match[]>; limited: boolean };

// Keep dense input (e.g. one repeated character) from generating unbounded highlight nodes.
export function findMatches(lines: DiagnosticLine[], query: string): MatchIndex {
    const hits: Match[] = [], byLine = new Map<number, Match[]>();
    const result = {hits, byLine, limited: false};
    if (!query) return result;
    const needle = query.toLowerCase();
    for (const {text, number} of lines) {
        const lower = text.toLowerCase();
        // Case folding can expand individual characters. Translate positions back to the source.
        const offsets: number[] = [];
        if (lower.length !== text.length) {
            for (let i = 0; i < text.length; i++) {
                for (let n = text[i].toLowerCase().length; n > 0; n--) offsets.push(i);
            }
        }
        for (let at = lower.indexOf(needle); at >= 0; at = lower.indexOf(needle, at + needle.length)) {
            if (hits.length === 2000) return {...result, limited: true};
            const last = at + needle.length - 1;
            const hit = {line: number, start: offsets[at] ?? at, end: (offsets[last] ?? last) + 1, index: hits.length};
            hits.push(hit);
            if (!byLine.has(number)) byLine.set(number, []);
            byLine.get(number)!.push(hit);
        }
    }
    return result;
}

export function frameGroups(lines: DiagnosticLine[]) {
    const groups = new Map<number, number>();
    for (let i = 0; i < lines.length;) {
        if (lines[i].kind !== 'frame') { i++; continue; }
        const start = i;
        while (lines[i]?.kind === 'frame') i++;
        groups.set(lines[start].number, i - start);
    }
    return groups;
}

// These links point to reported facts. A frame is not necessarily the cause of the failure.
export function exceptionLinks(lines: DiagnosticLine[]) {
    const links: {line: number; label: string}[] = [];
    const inner = lines.find(l => l.kind === 'inner');
    if (inner) links.push({line:inner.number, label:'Inner exception'});
    const frame = lines.find(l => l.kind === 'frame');
    if (frame) {
        const source = /(?:\sin\s|[\\/])([^\\/:\r\n]{1,90}):line (\d+)\s*$/i.exec(frame.text);
        links.push({line:frame.number, label: source ? source[1] + ' · line ' + source[2] : 'First stack frame'});
    }
    const code = lines.find(l=>l.key && /^error\s*code$/i.test(l.key) && l.value?.trim());
    if (code) links.push({line:code.number, label:code.value!.length <= 50 ? 'Error code ' + code.value : 'Error code'});
    return links;
}

export function plainLines(text: string): DiagnosticLine[] {
    const lines = text.split(/\r\n?|\n/);
    return (lines.length > 10000 ? [text] : lines).map((text, index) => ({number: index + 1, text, kind: 'plain'}));
}

export type Token = {start: number; end: number; style: string};
export function tokensFor(line: DiagnosticLine): Token[] {
    const spans: Token[] = [];
    const {text, kind} = line;
    let cursor = 0;
    function tag(value: string | undefined, style: string) {
        if (!value) return;
        const start = text.indexOf(value, cursor);
        if (start < 0) return;
        cursor = start + value.length;
        spans.push({start, end: cursor, style});
    }
    if (line.level && line.timestamp && text.indexOf(line.level) < text.indexOf(line.timestamp)) {
        tag(line.level, 'level');
        tag(line.timestamp, 'time');
    } else {
        tag(line.timestamp, 'time');
        tag(line.level, 'level');
    }
    tag(line.key, 'key');
    if (kind === 'frame') tag(text.slice(cursor).match(/^\s*at\s+([^(]+)/)?.[1], 'method');
    if (kind === 'exception' || kind === 'inner') {
        // Search only the type prefix. Keep one extra character to check the real word boundary.
        const limit = 1024;
        const match = /(?<![\w.+`])[\w.+`]+(?:Exception|Fault)\b/.exec(text.slice(cursor, cursor + limit + 1));
        if (match && match.index + match[0].length <= limit) tag(match[0], 'exception');
    }
    if (kind === 'json' || text.trimStart().startsWith('"'))
        tag(text.slice(cursor).match(/^\s*("(?:[^"\\]|\\.)*")\s*:/)?.[1], 'key');
    return spans;
}
