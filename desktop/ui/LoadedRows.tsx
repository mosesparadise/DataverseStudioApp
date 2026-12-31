import {memo, useId, useMemo, useRef, useState, type KeyboardEvent} from 'react'
import type {TraceRow} from '../../src/Studio.Client/src/contracts'
import {Btn, Dialog, Facts} from '../../src/Studio.Client/src/Controls'
import {duration, label, mode, name, timestamp} from '../../src/Studio.Client/src/trace'

// This list works on the metadata already returned by Workspace. Filtering never issues a read.
const Cells = memo(function Cells({row}: {row: TraceRow}) {
    return <>
        <span title={row.typeName ?? ''}>{name(row)}</span>
        <span>{label(row)}</span>
        <span>{row.depth ?? '—'}</span>
        <span>{duration(row.durationMs)}</span>
    </>
})

const rowHeight = 38
// Up to 510 CSS pixels of list plus a buffer on either side, including at high zoom.
const windowRows = 32

export function LoadedRows({rows, investigate}: {rows: TraceRow[]; investigate: (row: TraceRow) => void}) {
    const [open, show] = useState(false)
    const [query, filter] = useState('')
    const [selection, select] = useState('')
    const list = useRef<HTMLDivElement>(null)
    const listId = useId()
    const [start, setStart] = useState(0)
    const items = useMemo(() => rows.map(row => ({
        row,
        text: [name(row), row.typeName, label(row), row.id, row.correlationId, row.requestId].join(' ').toLowerCase()
    })), [rows])
    const matches = useMemo(() => {
        const key = query.trim().toLowerCase()
        return key ? items.filter(r => r.text.includes(key)) : items
    }, [items, query])
    const index = Math.max(0, matches.findIndex(r => r.row.id === selection))
    const selected = matches[index]?.row
    const first = Math.max(0, Math.min(start, matches.length - windowRows))
    const visible = Array.from({length: Math.min(matches.length, windowRows)}, (_, i) => i + first)
    // Always keep the active option in the accessibility tree when scrolling with the mouse.
    if (selected && !visible.includes(index)) visible.push(index)
    function reset(value: string) {
        filter(value)
        select('')
        setStart(0)
        if (list.current) list.current.scrollTop = 0
    }
    function navigate(e: KeyboardEvent<HTMLDivElement>) {
        if (!selected) return
        const viewport = e.currentTarget
        const page = Math.max(1, Math.floor(viewport.clientHeight / rowHeight) - 1)
        const moves = new Map([['Home', 0], ['End', matches.length - 1], ['ArrowDown', index + 1],
            ['ArrowUp', index - 1], ['PageDown', index + page], ['PageUp', index - page]])
        const target = moves.get(e.key)
        if (target === undefined) return
        e.preventDefault()
        const next = Math.min(matches.length - 1, Math.max(0, target))
        select(matches[next].row.id)
        const top = next * rowHeight
        if (top < viewport.scrollTop) viewport.scrollTop = top
        if (top + 2 * rowHeight > viewport.scrollTop + viewport.clientHeight)
            viewport.scrollTop = top + 2 * rowHeight - viewport.clientHeight
    }
    return <>
        <Btn icon="list" disabled={!rows.length} onClick={() => {
            reset('')
            show(true)
        }}>Loaded executions</Btn>
        {open && <Dialog title="Loaded executions" close={() => show(false)}
                         footer={<><Btn onClick={() => show(false)}>Close</Btn>
                             <Btn kind="primary" icon="activity" disabled={!selected} onClick={() => {
                                 show(false)
                                 investigate(selected)
                             }}>Inspect execution</Btn></>}>
            <section className="d-executions">
                <label className="live-input">Filter by plug-in, operation or ID
                    <input spellCheck={false} autoComplete="off" value={query} maxLength={160}
                           onChange={e => reset(e.target.value)}/>
                </label>
                <p role="status">
                    {matches.length.toLocaleString()} of {rows.length.toLocaleString()} executions
                </p>
                <div className="d-columns">
                    <div className="d-list" ref={list} role="listbox" tabIndex={0} aria-label="Loaded executions"
                         aria-activedescendant={selected ? listId + index : undefined} onKeyDown={navigate}
                         onScroll={e => setStart(Math.max(0, Math.floor(e.currentTarget.scrollTop / rowHeight) - 8))}>
                        <div className="d-list-row d-list-head" aria-hidden="true" style={{height: rowHeight}}><span>Plug-in</span><span>Operation</span>
                            <span>Depth</span><span>Time</span></div>
                        <div role="presentation" style={{height: matches.length * rowHeight, position: 'relative'}}>
                            {visible.map(i => {
                                const row = matches[i].row
                                return <div key={row.id} className="d-list-row" role="option" id={listId + i}
                                    aria-posinset={i + 1} aria-setsize={matches.length} aria-selected={i === index}
                                    style={{height: rowHeight, top: i * rowHeight}}
                                    onClick={() => {select(row.id); list.current?.focus({preventScroll: true})}}>
                                    <Cells row={row}/>
                                </div>
                            })}
                        </div>
                        {!matches.length && <p>No loaded executions match this filter.</p>}
                    </div>
                    {selected && <div className="d-summary">
                        <h3>{name(selected)}</h3>
                        <Facts items={[['Operation', label(selected)], ['Start', timestamp(selected.startedAt, true)],
                            ['Time', duration(selected.durationMs)], ['Mode', mode(selected)], ['Depth', selected.depth],
                            ['Trace ID', selected.id], ['Correlation', selected.correlationId]]}/>
                    </div>}
                </div>
            </section>
        </Dialog>}
    </>
}
