import {
    createContext, useContext, useEffect, useLayoutEffect, useMemo, useRef, useState,
    type KeyboardEvent, type ReactNode, type RefObject
} from 'react';
import {createPortal} from 'react-dom';
import {Btn, Notice, Tool} from './Controls';
import {Icon} from './Icon';
import {reason} from './api';
import {duration, label, name, timestamp} from './trace';
import type {Detail, TraceApi, TraceRow} from './contracts';
import {parseDiagnostics, type DiagnosticLine} from './diagnostics';
import {exceptionLinks, findMatches, frameGroups, plainLines, tokensFor, type Match} from './reader';
import './styles/reader.css';

// Only a verified desktop workspace supplies this value. The web reader always requires masked data.
export const UnmaskedSession = createContext<{maskNow: () => void; busy: boolean} | null>(null);

export function UnmaskedWarning() {
    const session = useContext(UnmaskedSession);
    if (!session) return null;
    return <div className="reader-warning">
        <Icon name="alert" size={17}/>
        <span role="status"><strong>Unmasked for this session.</strong> Text may contain credentials or personal data.</span>
        <Btn kind="text-btn" icon="shield" disabled={session.busy} onClick={session.maskNow}
            title="Restore masking and clear this investigation">Mask now</Btn>
    </div>;
}

type Section = 'Trace messages' | 'Exception';
type Props = {
    section: Section; change: (section: Section) => void;
    row: TraceRow; snapshot: string; api: TraceApi;
};

export function DiagnosticReader({section, change, row, snapshot, api}: Props) {
    const [expanded, expand] = useState(false);
    const dialog = useRef<HTMLDialogElement>(null);
    const tools = useRef<HTMLDivElement>(null);
    const mount = useRef<HTMLDivElement>(null);
    const field = section === 'Exception' ? 'exceptiondetails' : 'messageblock';
    const position = useRef<(() => void) | null>(null);
    const inlineHeight = useRef('');

    function resize(open: boolean) {
        position.current?.();
        if (open) {
            // Keep the underlying page at the same height while the viewer is in the top layer.
            inlineHeight.current = mount.current!.querySelector<HTMLElement>('.reader')?.style.height ?? '';
            mount.current!.style.height = mount.current!.offsetHeight + 'px';
            dialog.current!.showModal();
        } else {
            dialog.current!.close();
            mount.current!.style.removeProperty('height');
            if (!position.current) {
                mount.current!.closest('.execution-inspector')
                    ?.querySelector<HTMLElement>('.inspector-tabs [aria-pressed=true]')?.focus();
            }
        }
        expand(open);
    }

    return <div className="reader-mount" ref={mount}>
        <dialog ref={dialog} className="reader-dialog" aria-label="Expanded execution details"
                onCancel={e => {e.preventDefault(); resize(false)}}>
            <header className="reader-head">
                <div className="reader-identity">
                    <span className="reader-symbol"><Icon name="code" size={20}/></span>
                    <div><h2 title={row.typeName || undefined}>{name(row)}</h2>
                        <p>{label(row)} · Depth {row.depth ?? '?'} · {duration(row.durationMs)} · {timestamp(row.startedAt, true)}</p>
                    </div>
                </div>
                <div className="reader-switch" role="group" aria-label="Diagnostic section">
                    {(['Trace messages','Exception'] as const).map(t =>
                        <button key={t} type="button" aria-pressed={section===t} onClick={()=>change(t)}>{t}</button>)}
                </div>
                <Tool label="Close expanded reader (Esc)" icon="close" onClick={()=>resize(false)}/>
            </header>
            {expanded && <UnmaskedWarning/>}
            <div className="reader-stage" ref={tools}/>
        </dialog>
        <Field key={field} field={field} api={api} traceId={row.id} snapshot={snapshot} portal={expanded ? tools.current : null}
               savePosition={position} inlineHeight={inlineHeight.current} expand={()=>resize(true)}/>
    </div>;
}

type FieldProps = {
    api: TraceApi; snapshot: string; traceId: string; field: 'exceptiondetails' | 'messageblock';
    portal: HTMLDivElement | null; savePosition: RefObject<(() => void) | null>; expand: () => void; inlineHeight: string;
};

function Field(props: FieldProps) {
    const {api, snapshot, traceId, field, portal} = props;
    const unmasked = useContext(UnmaskedSession) !== null;
    const [detail, set] = useState<Detail>(), [error, fail] = useState(''), [retry, attempt] = useState(0);
    useEffect(() => {
        const controller = new AbortController();
        fail('');
        api<Detail>('detail', {snapshotId:snapshot, traceId, field}, controller.signal)
            .then(value=>{
                if (controller.signal.aborted) return;
                if (value.text && (value.unmasked ?? false) !== unmasked)
                    fail('Trace access changed. Reopen the investigation to read this field.');
                else set(value);
            })
            .catch(e=>{if (!controller.signal.aborted) fail(reason(e))});
        return () => controller.abort();
    }, [field, traceId, snapshot, api, retry, unmasked]);

    if (detail?.text && detail.state !== 'emptyOrRestricted' && (detail.unmasked ?? false) === unmasked)
        return <Reader {...props} text={detail.text} unmasked={unmasked} clipped={detail.state === 'clipped'}/>;
    const status = <div className="reader-status">
        {error ? <Notice danger>{error} <Btn onClick={()=>attempt(retry+1)}>Retry</Btn></Notice>
            : !detail ? <span role="status">Reading {unmasked ? 'unmasked' : 'masked'} text…</span>
            : <Notice>No {field === 'exceptiondetails' ? 'exception details' : 'trace messages'} were returned.
                The field may be empty or restricted by Dataverse.</Notice>}
    </div>;
    return portal ? createPortal(status,portal) : status;
}

function paint(line: DiagnosticLine, hits: Match[] | undefined, current: number, formatted: boolean) {
    const spans = formatted ? tokensFor(line) : [];
    if (!hits && !spans.length) return line.text || '\u00a0';
    const parts: ReactNode[] = [];
    const text = line.text;
    let pos = 0;
    // Only create React text nodes. A hit can span several style tokens.
    function normal(end: number) {
        for (const span of spans) {
            if (span.start >= end || span.end <= pos) continue;
            if (pos < span.start) parts.push(text.slice(pos,span.start));
            const start = Math.max(pos,span.start);
            pos = Math.min(span.end,end);
            parts.push(<span key={'t'+start} className={'rd-'+span.style}>{text.slice(start,pos)}</span>);
        }
        if (pos < end) parts.push(text.slice(pos,end));
        pos = end;
    }
    for (const hit of hits || []) {
        normal(hit.start);
        parts.push(<mark key={hit.index} aria-current={current === hit.index ? 'true' : undefined}>
            {text.slice(hit.start,hit.end)}</mark>);
        pos = hit.end;
    }
    normal(text.length);
    return parts;
}

type Anchor = {line?:string; source?:string; offset:number; left:number; top:number; bottom:boolean};
function capture(el: HTMLElement): Anchor {
    const rows = el.querySelectorAll<HTMLElement>('[data-line]');
    let lo = 0, hi = rows.length;
    while (lo < hi) {
        const mid = (lo+hi) >>> 1;
        if (rows[mid].offsetTop <= el.scrollTop) lo = mid + 1;
        else hi = mid;
    }
    const row = rows[lo-1];
    return {
        line:row?.dataset.line, source:row?.dataset.source,
        offset:el.scrollTop-(row?.offsetTop||0), top:el.scrollTop, left:el.scrollLeft,
        bottom:el.scrollTop>0 && el.scrollHeight-el.scrollTop-el.clientHeight<2
    };
}

function Reader({field, portal, clipped, text, expand, savePosition, inlineHeight, unmasked}: FieldProps & {
    text:string; clipped:boolean; unmasked:boolean
}) {
    const exception = field === 'exceptiondetails';
    const visibility = unmasked ? 'Unmasked' : 'Masked';
    const [formatted, format] = useState(true), [wrap, setWrap] = useState(true), [font, setFont] = useState(13);
    const [query, setQuery] = useState(''), [only, filter] = useState(false), [selected, select] = useState(0);
    const [folded, fold] = useState(new Set<number>());
    const view = useRef<HTMLDivElement>(null), input = useRef<HTMLInputElement>(null);
    const expandButton = useRef<HTMLButtonElement>(null);
    const anchor = useRef<Anchor | null>(null);
    const doc = useMemo(()=>formatted ? parseDiagnostics(text,exception) : {lines:plainLines(text)},[text,formatted,exception]);
    const {lines,summary} = doc;
    const links = useMemo(()=>summary ? exceptionLinks(lines) : [],[lines,summary]);
    const groups = useMemo(()=>frameGroups(lines),[lines]);
    const index = useMemo(()=>findMatches(lines,query),[lines,query]);
    const count = index.hits.length;
    const current = count ? Math.min(count - 1,selected) : 0;
    const filtered = only && !!query;
    const sections = useMemo(()=>{
        const list: {number:number; title:string}[] = [];
        for (const line of lines) {
            let title = '';
            if (groups.has(line.number)) title = 'Stack trace';
            else if (line.kind==='inner') title = 'Inner exception';
            else if (line.kind==='exception') title = 'Exception';
            else if (line.kind==='error') title = 'Error';
            else if (line.kind==='warning') title = 'Warning';
            else if (line.key && /^error\s*code$/i.test(line.key)) title = 'Error code';
            else if (line.kind==='json' && lines[line.number-2]?.sourceNumber!==line.sourceNumber) title = 'JSON';
            else if (line.kind!=='json' && lines[line.number]?.kind==='json' &&
                lines[line.number].sourceNumber===line.sourceNumber) title = 'JSON';
            if (title) list.push({number:line.number,title});
        }
        return list;
    },[lines,groups]);

    const remember = (changingMode=false)=>{
        if (!view.current) return;
        anchor.current = capture(view.current);
        if (changingMode) anchor.current.line = undefined;
    };
    useLayoutEffect(()=>{
        savePosition.current = remember;
        return ()=>{savePosition.current = null};
    },[savePosition]);
    useLayoutEffect(()=>{
        const el = view.current!, a = anchor.current;
        if (!a) return;
        const row = a.source && el.querySelector<HTMLElement>(a.line ?
            '[data-line="'+a.line+'"]' : '[data-source="'+a.source+'"]');
        el.scrollTop = a.bottom ? el.scrollHeight : row ? row.offsetTop+Math.min(a.offset, row.offsetHeight-1) : a.top;
        el.scrollLeft = a.left;
        anchor.current = null;
    },[portal,wrap,font,formatted]);
    const previousPortal = useRef(portal);
    useLayoutEffect(()=>{
        if (portal) view.current?.focus({preventScroll:true});
        else {
            if (previousPortal.current) expandButton.current?.focus({preventScroll:true});
            // Loading a field can make the inspector taller than it was at the time of the click.
            view.current?.closest('.execution-inspector')?.scrollIntoView({block:'nearest'});
        }
        previousPortal.current = portal;
    },[portal]);

    function revealCurrent() {
        const el = view.current!;
        const hit = el.querySelector<HTMLElement>('mark[aria-current=true]');
        if (!hit) return;
        const p = el.getBoundingClientRect(), b = hit.getBoundingClientRect();
        const gutter = el.querySelector('.reader-number')?.getBoundingClientRect().width ?? 0;
        el.scrollTop += b.top - p.top - el.clientHeight * .35;
        if (b.left < p.left+gutter || b.right > p.left+el.clientWidth)
            el.scrollLeft += b.left - p.left - gutter - 12;
    }
    useLayoutEffect(()=>{
        if (count) revealCurrent();
    },[current,index,filtered,count,portal,wrap,font]);

    function find(q: string) {
        setQuery(q);
        select(0);
        if (!q) filter(false);
    }
    function step(n: number) {
        if (count===1) revealCurrent();
        else if (count) select((current+n+count)%count);
    }
    function keys(e: KeyboardEvent) {
        if (((e.ctrlKey||e.metaKey) && e.key.toLowerCase()==='f') ||
            (e.key==='/' && e.target!==input.current)) {
            e.preventDefault();e.stopPropagation();
            input.current?.select();
        } else if (e.key==='F3' || (e.target===input.current && e.key==='Enter')) {
            e.preventDefault(); step(e.shiftKey?-1:1);
        }
    }
    function jump(where: number | 'top' | 'end') {
        const el=view.current!;
        if (where==='top' || where==='end') el.scrollTop=where==='top'?0:el.scrollHeight;
        else {
            const item=el.querySelector<HTMLElement>('[data-section="'+where+'"], [data-line="'+where+'"]');
            if (item) {
                el.scrollTop=item.offsetTop-6;
                if (!window.matchMedia('(prefers-reduced-motion: reduce)').matches)
                    item.animate([{backgroundColor:'var(--accent-border)'},{backgroundColor:'transparent'}],900);
            }
        }
        el.scrollLeft=0;
        el.focus({preventScroll:true});
    }

    const visible: ReactNode[] = [];
    let hiddenUntil = 0;
    for (const line of lines) {
        const n = line.number, hits = index.byLine.get(n);
        if ((filtered && !hits) || n < hiddenUntil) continue;
        const frames = groups.get(n);
        if (frames && !filtered) {
            const locked = !!query && index.hits.some(h=>h.line>=n && h.line<n+frames);
            const collapsed = folded.has(n) && !locked;
            if (collapsed) hiddenUntil=n+frames;
            visible.push(<button className="reader-frame-group" type="button" data-section={n} key={'g'+n}
                aria-expanded={!collapsed} disabled={locked} title={locked?'A search match is inside these frames':undefined}
                onClick={()=>fold(prev=>{
                    const next=new Set(prev);
                    if(next.has(n))next.delete(n);else next.add(n);
                    return next;
                })}>
                <Icon name={collapsed?'chevron':'down'} size={15}/>Stack trace
                <span>{frames} {frames===1?'frame':'frames'}</span>
            </button>);
            if (collapsed) continue;
        }
        visible.push(<div key={n} className={'reader-line kind-'+line.kind} data-line={n} data-source={line.sourceNumber ?? n}>
            <span className="reader-number" aria-hidden="true">{n}</span>
            <div className="reader-text">{paint(line,hits,current,formatted)}</div>
        </div>);
    }
    const content = <section className={'reader'+(portal?' expanded':'')} onKeyDown={keys}
                            style={!portal && inlineHeight ? {height:inlineHeight} : undefined}
                            aria-label={exception?'Exception reader':'Trace message reader'}>
        <div className="reader-bar">
            <div className="reader-find">
                <Icon name="search" size={15}/>
                <input ref={input} aria-label={'Find in '+visibility.toLowerCase()+' text'} type="search" spellCheck={false} maxLength={120}
                       autoComplete="off" placeholder="Find in text…" value={query} onChange={e=>find(e.target.value)}/>
                {query && <span role="status" className="reader-count">
                    {count ? (current+1)+' / '+count+(index.limited?'+':'') : 'No matches'}
                </span>}
                <Tool label="Previous match (Shift+Enter)" icon="up" disabled={!count} onClick={()=>step(-1)}/>
                <Tool label="Next match (Enter)" icon="down" disabled={!count} onClick={()=>step(1)}/>
                <Tool label="Show matching lines only" icon="filter" disabled={!query} aria-pressed={filtered}
                      onClick={()=>filter(!only)}/>
            </div>
            <div className="reader-actions">
                <div className="reader-switch" role="group" aria-label="Text display">
                    {['Formatted','Plain text'].map((v,i)=><button type="button" key={v} aria-pressed={formatted===(i===0)}
                        onClick={()=>{if(formatted!==(i===0)){remember(true);format(i===0)}}}>{v}</button>)}
                </div>
                <Tool icon="wrap" label="Wrap long lines" aria-pressed={wrap} onClick={()=>{remember();setWrap(!wrap)}}/>
                {!portal && <button ref={expandButton} type="button" className="reader-expand" onClick={expand}>
                    <Icon name="expand" size={15}/>Expand</button>}
            </div>
        </div>
        {clipped && <div className="reader-note" role="status">This response was truncated by the server.</div>}
        {index.limited && <div className="reader-note" role="status">Showing the first 2,000 matches. Refine your search for more.</div>}
        <div className={'reader-scroll'+(wrap?' wrap':'')} ref={view} role="region" tabIndex={0}
             aria-label={visibility+(exception?' exception details':' trace messages')} style={{fontSize:font}}>
            {summary && !filtered && <div className="reader-summary">
                <Icon name="error" size={18}/><div><strong>{summary.type}</strong>
                <p>{summary.message}</p>
                {!!links.length && <div className="reader-links">{links.map(link=>
                    <button type="button" key={link.line} onClick={()=>jump(link.line)}>
                        {link.label}<Icon name="down" size={13}/>
                    </button>)}</div>}</div>
            </div>}
            <div className="reader-lines">{visible.length ? visible :
                <div className="reader-empty">No lines matched. <button onClick={()=>find('')}>Clear search</button></div>}</div>
        </div>
        <footer className="reader-foot">
            <span className="reader-info"><Icon name={unmasked?'alert':'shield'} size={14}/>{visibility} · {filtered ? index.byLine.size+' of ':''}
                {lines.length} {lines.length===1?'line':'lines'}</span>
            {sections.length>0 && !filtered && <select value="" aria-label="Jump to section" onChange={e=>jump(Number(e.target.value))}>
                <option disabled value="">Jump to…</option>
                {sections.map(s=><option key={s.number} value={s.number}>{s.title} · Line {s.number}</option>)}
            </select>}
            <div className="reader-font">
                <Tool icon="minus" label="Decrease text size" disabled={font<=11} onClick={()=>{remember();setFont(font-1)}}/>
                <span>{font}px</span>
                <Tool icon="plus" label="Increase text size" disabled={font>=20} onClick={()=>{remember();setFont(font+1)}}/>
            </div>
            <div className="reader-jumps">
                <Tool icon="top" label="Jump to top" onClick={()=>jump('top')}/>
                <Tool icon="bottom" label="Jump to bottom" onClick={()=>jump('end')}/>
            </div>
        </footer>
    </section>;
    return portal ? createPortal(content,portal) : content;
}
