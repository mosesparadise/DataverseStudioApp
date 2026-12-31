// Classify only the text authorized for display. Every hint points to literal text on the displayed line.
export type LineKind = 'plain' | 'trace' | 'info' | 'debug' | 'warning' | 'error' | 'exception' | 'inner' | 'frame' | 'key' | 'json' | 'divider';
export type DiagnosticLine = {
    number: number;
    sourceNumber?: number;
    text: string;
    kind: LineKind;
    timestamp?: string;
    level?: string;
    key?: string;
    value?: string;
};
export type DiagnosticDoc = { lines: DiagnosticLine[]; summary?: {type: string; message: string} };

const maxInput = 128 * 1024; // The server caps each detail field at 128 KiB.
const maxLines = 4096;
const maxDepth = 24;
const clock = /^(?:\+\d{1,15}(?:[.,]\d{1,9})?(?:[ \t]?[a-zµμ]{1,12})?|(?:(?:\d{4}[-/]\d\d[-/]\d\d|\d{1,2}\/\d{1,2}\/\d{4})[T ])?\d{1,2}:\d{2}:\d{2}(?:[.,]\d{1,9})?(?: ?(?:Z|UTC|GMT|[+-]\d\d:?\d\d|AM|PM))?)(?=$|[\]\s|,;-])/i;
const severity = /^(trace|trce|verbose|vrb|debug|dbug|dbg|information|info|inf|warning|warn|wrn|error|err|fail|critical|crit|fatal|ftl)(?=$|[\]\s:|,;-])/i;
const header = /^(?:unhandled\s+)?exception(?:\s*type)?\s*[:=]\s*/i;
const typed = /^[\w.+]*(?:Exception|Fault)(?:`\d{1,3}(?:\[[^\r\n]{1,768}\])?)?(?: \([^)]+\))?$/;
const property = /^([A-Za-z_][\w .()[\]/-]{0,70}?)\s*[:=](?!\/\/)\s*/;
const faultElement = /^<(?:[\w.-]+:)?(OrganizationServiceFault|OrganizationServiceFaultDetail|Fault)(?=[\s>])/;
const xmlProperty = /^<(?:[\w.-]+:)?(Message|ActivityId|Timestamp|ErrorCode|TraceText|ExceptionSource|OriginalException|HelpLink|faultstring)(?:\s[^>]{0,256})?>([^<]*)<\//i;

function levelKind(level: string): LineKind {
    if (/^(?:warning|warn|wrn)$/i.test(level)) return 'warning';
    if (/^(?:error|err|fail|critical|crit|fatal|ftl)$/i.test(level)) return 'error';
    if (/^(?:information|info|inf)$/i.test(level)) return 'info';
    if (/^(?:debug|dbug|dbg)$/i.test(level)) return 'debug';
    return 'trace';
}

// Read at most two adjacent prefix tokens. Leave category names and separators intact in line.text.
function prefixes(line: DiagnosticLine) {
    let rest = line.text.trimStart();
    for (let n = 0; n < 2; n++) {
        const bracketed = rest.startsWith('[');
        const token = bracketed ? rest.slice(1) : rest;
        const time = !line.timestamp && clock.exec(token)?.[0];
        const level = !line.level && (severity.exec(token)?.[0] ||
            (line.timestamp && bracketed && /^[\w.][\w .:/+-]{0,95}(?=\]\s*[-|])/.exec(token)?.[0]));
        const value = time || level;
        if (!value || (bracketed && token[value.length] !== ']')) break;
        if (time) line.timestamp = value;
        else line.level = value;
        rest = token.slice(value.length + Number(bracketed)).trimStart();
        // Keep a divider or inner exception arrow separate from a single trace separator.
        rest = rest.replace(/^(?:[-:|,;](?!-))\s*/, '');
    }
    if (line.level) line.kind = levelKind(line.level);
    else if (line.timestamp) line.kind = 'trace';
    return rest;
}

function classify(line: DiagnosticLine, body: string, fault: {type?: string; message?: string}) {
    if (/^(?:-{2,}>|(?:\(#\d+\)\s*)?inner\s*(?:exception|fault)\b|<[\w.-]*:?InnerFault\b)/i.test(body)) {
        line.kind = 'inner';
        return;
    }
    if (/^(?:-{3,}|={3,}|\*{3,}|_{3,})/.test(body)) {
        line.kind = 'divider';
        return;
    }
    if (/^at\s+\S+\s*\(/i.test(body)) {
        line.kind = 'frame';
        return;
    }
    const element = faultElement.exec(body);
    if (element) {
        line.kind = 'exception';
        fault.type ||= element[1];
        return;
    }
    const prefix = header.exec(body)?.[0] || '';
    const content = body.slice(prefix.length);
    const colon = content.indexOf(':');
    const type = (colon < 0 ? content : content.slice(0, colon)).trimEnd();
    const hasType = type.length <= 1024 && typed.test(type) && (type !== 'Exception' || prefix !== '');
    if (prefix || hasType) {
        line.kind = 'exception';
        if (hasType && !fault.type) {
            fault.type = type;
            if (colon >= 0) fault.message = content.slice(colon + 1).trim();
        }
        // In "System.Exception: ..." the text before the colon is a type, not a field name.
        if (!prefix) return;
    }
    const xml = xmlProperty.exec(body);
    const field = property.exec(body);
    if (xml || field) {
        line.key = (xml || field)![1];
        line.value = xml ? xml[2] : body.slice(field![0].length).trimEnd();
        if (/^(?:exception\s*message|message|faultstring)$/i.test(line.key) && fault.type && !fault.message) {
            fault.message = line.value;
        }
        if (/^exception\s*message$/i.test(line.key)) line.kind = 'exception';
        else if (line.kind === 'plain' || line.kind === 'trace') line.kind = 'key';
    }
}

// JSON.parse validates syntax only. Copy the original lexemes instead of reserializing floats,
// duplicate keys, escapes or a possible "__proto__" property. Never decode strings into markup.
function pretty(input: string, allowance: number): string[] | undefined {
    try { JSON.parse(input); } catch { return; }
    let quoted = false, depth = 0, size = 0, row = '';
    const lines: string[] = [];
    const newline = () => {
        size += row.length + 1;
        lines.push(row);
        row = '  '.repeat(depth);
    };
    for (let i = 0; i < input.length; i++) {
        const ch = input[i];
        if (quoted) {
            row += ch;
            if (ch === '\\') row += input[++i];
            else if (ch === '"') quoted = false;
        } else if (ch === '"') {
            quoted = true;
            row += ch;
        } else if (ch === '[' || ch === '{') {
            row += ch;
            while (/\s/.test(input[i+1])) i++;
            if (input[i+1] === '}' || input[i+1] === ']') row += input[++i];
            else {
                if (++depth > maxDepth) return;
                newline();
            }
        } else if (ch === '}' || ch === ']') {
            depth--;
            newline();
            row += ch;
        } else if (ch === ',') {
            row += ch;
            newline();
        } else if (ch === ':') row += ': ';
        else if (!/\s/.test(ch)) row += ch;
        if (size + row.length > allowance || lines.length >= maxLines) return;
    }
    lines.push(row);
    return lines;
}

// Find the end of a multiline JSON value without repeatedly scanning malformed nested openers.
function jsonBlock(source: string[], index: number, start: number, budget: {scan: number; growth: number}) {
    let depth = 0;
    for (let j = index; j < source.length; j++) {
        const part = j === index ? source[j].slice(start) : source[j];
        budget.scan -= part.length + 1;
        if (budget.scan < 0) return;
        let quoted = false;
        for (let k = 0; k < part.length; k++) {
            const ch = part[k];
            if (quoted && ch === '\\') k++;
            else if (ch === '"') quoted = !quoted;
            else if (!quoted && (ch === '[' || ch === '{')) depth++;
            else if (!quoted && (ch === ']' || ch === '}')) depth--;
        }
        if (quoted || depth < 0) return;
        if (depth !== 0) continue;
        const raw = source.slice(index, j+1).join('\n').slice(start);
        const formatted = pretty(raw, Math.min(raw.length * 4 + 64, raw.length + budget.growth));
        if (!formatted) return;
        budget.growth -= Math.max(0, formatted.join('\n').length - raw.length);
        return {end: j, formatted};
    }
}

export function parseDiagnostics(text: string, exception: boolean): DiagnosticDoc {
    const plain = (): DiagnosticDoc => ({lines: [{number: 1, text, kind: 'plain'}]});
    if (text.length > maxInput) return plain();
    const source = text.split(/\r\n?|\n/, maxLines + 1);
    if (source.length > maxLines) return plain();
    const lines: DiagnosticLine[] = [];
    const budget = {scan: 2 * (text.length + 1), growth: maxInput};
    const fault: {type?: string; message?: string} = {};
    for (let index = 0; index < source.length; index++) {
        const raw = source[index];
        const line: DiagnosticLine = {number: lines.length + 1, sourceNumber: index + 1, text: raw, kind: 'plain'};
        const body = prefixes(line);
        classify(line, body, fault);
        const payload = line.value ?? body;
        if (payload.startsWith('{') || payload.startsWith('[')) {
            const start = line.value !== undefined ? raw.trimEnd().length - payload.length : raw.length - body.length;
            const block = jsonBlock(source, index, start, budget);
            if (block) {
                if (lines.length + block.formatted.length > maxLines) return plain();
                line.text = raw.slice(0, start) + block.formatted[0];
                if (line.value !== undefined) line.value = block.formatted[0];
                else line.kind = 'json';
                lines.push(line);
                for (const text of block.formatted.slice(1))
                    lines.push({number: lines.length + 1, sourceNumber: index + 1, text, kind: 'json'});
                index = block.end;
                continue;
            }
        }
        lines.push(line);
        if (lines.length > maxLines) return plain();
    }
    // Keep unusually long messages in the source without duplicating a large body in the summary.
    if (exception && fault.type && fault.message && fault.message.length <= 2048)
        return {lines, summary: {type: fault.type, message: fault.message}};
    return {lines};
}
