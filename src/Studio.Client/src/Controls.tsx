import {useEffect, useId, useLayoutEffect, useRef} from 'react';
import type {ButtonHTMLAttributes, ReactNode} from 'react';
import {Icon, type SymbolName} from './Icon';

type ButtonProps = ButtonHTMLAttributes<HTMLButtonElement>;

export function Btn({kind = 'secondary', icon, children, className = '', type = 'button', ...rest}: ButtonProps & {
    icon?: SymbolName;
    kind?: string
}) {
    return <button type={type} className={`btn ${kind} ${className}`} {...rest}>{icon &&
        <Icon name={icon} size={15}/>}{children}</button>;
}

export function Tool({icon, label, ...attrs}: ButtonProps & { icon: SymbolName; label: string }) {
    return <button type="button" className="icon-btn" aria-label={label} title={label} {...attrs}><Icon name={icon}/>
    </button>;
}

export function Heading({area = 'Observability', title, description, children}: {
    area?: string;
    title: string;
    description: string;
    children?: ReactNode
}) {
    return <div className="page-heading">
        <div>
            <div className="eyebrow">{area.toUpperCase()}</div>
            <div className="title-row"><h1>{title}</h1></div>
            <p>{description}</p></div>
        <div className="heading-actions">{children}</div>
    </div>;
}

export function Empty({icon = 'search', title, children}: { icon?: SymbolName; title: string; children?: ReactNode }) {
    return <div className="empty-state">
        <div className="empty-icon"><Icon name={icon} size={28}/></div>
        <h3>{title}</h3>{children}</div>;
}

export function Notice({danger, children}: { danger?: boolean; children: ReactNode }) {
    return <div role={danger ? 'alert' : 'status'} className={'live-notice ' + (danger ? 'problem' : '')}><Icon
        name={danger ? 'alert' : 'info'}/>
        <div>{children}</div>
    </div>;
}

export function Dialog({title, children, close, footer}: {
    title: string;
    children: ReactNode;
    close: () => void;
    footer?: ReactNode
}) {
    const ref = useRef<HTMLDialogElement>(null), id = useId();
    // Close while the native dialog is still connected so focus returns to its opener.
    useLayoutEffect(() => {
        const d = ref.current!;
        d.showModal();
        return () => d.close();
    }, []);
    useEffect(() => {
        ref.current?.querySelector('.modal-body')?.scrollTo(0, 0);
    }, [title]);
    return <dialog className="modal live-dialog" ref={ref} aria-labelledby={id} onCancel={e => {
        e.preventDefault();
        close()
    }}>
        <div className="modal-header"><h2 id={id}>{title}</h2><Tool icon="close" label="Close dialog" onClick={close}/>
        </div>
        <div className="modal-body">{children}</div>
        {footer && <div className="modal-footer">{footer}</div>}
    </dialog>;
}

export function Facts({items}: { items: [string, ReactNode][] }) {
    return <dl className="live-facts">{items.map(([k, v]) => <div key={k}>
        <dt>{k}</dt>
        <dd>{v ?? 'Unknown'}</dd>
    </div>)}</dl>;
}

export function Copy({value, label}: { value: string; label: string }) {
    const ref = useRef<HTMLButtonElement>(null);
    return <button type="button" className="icon-btn" ref={ref} title={label} aria-label={label} onClick={async () => {
        const b = ref.current!;
        try {
            await navigator.clipboard.writeText(value);
            b.title = 'Copied';
            b.dataset.copy = '✓'
        } catch {
            b.title = 'Clipboard unavailable';
            b.dataset.copy = '!'
        }
        setTimeout(() => {
            b.title = label;
            delete b.dataset.copy
        }, 1800);
    }}><Icon name="copy" size={14}/></button>;
}
