// Static vector paths from the Studio v4 design reference.
const paths = {
    up: <path d="m6 15 6-6 6 6"/>,
    expand: <path d="M9 4H4v5m11-5h5v5M4 15v5h5m6 0h5v-5"/>,
    wrap: <path d="M3 5h18M3 11h14a4 4 0 0 1 0 8h-6m3-3-3 3 3 3M3 17h3"/>,
    top: <path d="M5 4h14m-13 10 6-6 6 6m-6-6v12"/>,
    bottom: <path d="M5 20h14M6 10l6 6 6-6m-6 6V4"/>,
    grid: <><rect x="3" y="3" width="7" height="7" rx="1.5"/><rect x="14" y="3" width="7" height="7" rx="1.5"/><rect x="3" y="14" width="7" height="7" rx="1.5"/><rect x="14" y="14" width="7" height="7" rx="1.5"/></>,
    activity: <><path d="M3 12h4l3-8 4 16 3-8h4"/></>,
    search: <><circle cx="10.5" cy="10.5" r="6.5"/><path d="m16 16 4.5 4.5"/></>,
    chart: <><path d="M4 3v17h17M8 15v-4m5 4V7m5 8V4"/></>,
    folder: <><path d="M3 7V5a2 2 0 0 1 2-2h5l2 3h7a2 2 0 0 1 2 2v11a2 2 0 0 1-2 2H5a2 2 0 0 1-2-2z"/></>,
    layers: <><path d="m12 3 10 6-10 6L2 9l10-6Zm-9 11 9 5 9-5M3 18l9 5 9-5"/></>,
    settings: <><path d="m9 3-.5 3-2 .9L4 6l-2 3 2 2v2l-2 2 2 3 2.5-.9 2 .9.5 3h4l.5-3 2-.9 2.5.9 2-3-2-2v-2l2-2-2-3-2.5.9-2-.9L14 3Z"/><circle cx="11.5" cy="12" r="3"/></>,
    chevron: <><path d="m9 5 7 7-7 7"/></>,
    down: <><path d="m6 9 6 6 6-6"/></>,
    arrow: <><path d="M4 12h16m-6-6 6 6-6 6"/></>,
    plus: <><path d="M12 5v14M5 12h14"/></>,
    close: <><path d="m6 6 12 12M6 18 18 6"/></>,
    check: <><path d="m5 12 4 4L19 6"/></>,
    checkCircle: <><circle cx="12" cy="12" r="9"/><path d="m8 12 3 3 5-6"/></>,
    alert: <><path d="m10.2 4-8 14a1.5 1.5 0 0 0 1.3 2h17a1.5 1.5 0 0 0 1.3-2l-8-14a1.5 1.5 0 0 0-2.6 0Z"/><path d="M12 9v4m0 3v.1"/></>,
    error: <><circle cx="12" cy="12" r="9"/><path d="m9 9 6 6m-6 0 6-6"/></>,
    clock: <><circle cx="12" cy="12" r="9"/><path d="M12 7v5l3 2"/></>,
    refresh: <><path d="M20 7v5h-5M4 17v-5h5"/><path d="M6.1 6.1A8 8 0 0 1 20 12M4 12a8 8 0 0 0 13.9 5.9"/></>,
    download: <><path d="M12 3v12m-5-5 5 5 5-5M4 16v4h16v-4"/></>,
    upload: <><path d="M12 16V4m-5 5 5-5 5 5M4 16v4h16v-4"/></>,
    copy: <><rect x="8" y="8" width="12" height="13" rx="2"/><path d="M16 8V3H3v13h5"/></>,
    bookmark: <><path d="M6 3h12v18l-6-4-6 4z"/></>,
    filter: <><path d="M4 6h16M7 12h10m-7 6h4"/></>,
    code: <><path d="m8 7-5 5 5 5m8-10 5 5-5 5m-3-12-2 18"/></>,
    tree: <><rect x="3" y="3" width="6" height="5" rx="1"/><rect x="15" y="10" width="6" height="5" rx="1"/><rect x="15" y="18" width="6" height="4" rx="1"/><path d="M6 8v12h9m-9-7h9"/></>,
    list: <><path d="M8 5h13M8 12h13M8 19h13M3 5h.1M3 12h.1M3 19h.1"/></>,
    waterfall: <><path d="M3 5h10M7 10h10M11 15h8M16 20h5"/></>,
    shield: <><path d="M12 2 3 6v6c0 5 9 10 9 10s9-5 9-10V6z"/><path d="m8 12 3 3 5-6"/></>,
    globe: <><circle cx="12" cy="12" r="9"/><path d="M3 12h18M12 3c5 5 5 13 0 18-5-5-5-13 0-18Z"/></>,
    database: <><ellipse cx="12" cy="5" rx="8" ry="3"/><path d="M4 5v14c0 4 16 4 16 0V5M4 12c0 4 16 4 16 0"/></>,
    info: <><circle cx="12" cy="12" r="9"/><path d="M12 11v6m0-10v.1"/></>,
    bolt: <><path d="m13 2-9 12h7l-1 8L21 9h-8z"/></>,
    external: <><path d="M14 3h7v7M21 3 10 14M10 3H3v18h18v-7"/></>,
    sun: <><circle cx="12" cy="12" r="4"/><path d="M12 2v2m0 16v2M2 12h2m16 0h2M5 5l1.5 1.5m11 11L19 19M5 19l1.5-1.5m11-11L19 5"/></>,
    moon: <><path d="M21 13A9 9 0 0 1 11 3a9 9 0 1 0 10 10Z"/></>,
    help: <><circle cx="12" cy="12" r="9"/><path d="M9 9a3 3 0 1 1 4 3c-1 .5-1 1-1 2m0 3v.1"/></>,
    link: <><path d="m10 13 4-4M8 16l-1 1a4 4 0 0 1-6-6l4-4a4 4 0 0 1 6 0m2 1 1-1a4 4 0 0 1 6 6l-4 4a4 4 0 0 1-6 0"/></>,
    play: <><path d="m7 4 14 8-14 8z"/></>,
    pause: <><path d="M8 4v16M16 4v16"/></>,
    trash: <><path d="M3 6h18M9 6V3h6v3M5 6l1 15h12l1-15M10 10v7m4-7v7"/></>,
    mail: <><rect x="3" y="5" width="18" height="14" rx="2"/><path d="m3 6 9 7 9-7"/></>,
    command: <><path d="M8 8H5a3 3 0 1 1 3-3v14a3 3 0 1 1-3-3h14a3 3 0 1 1-3 3V5a3 3 0 1 1 3 3Z"/></>,
    menu: <><path d="M4 6h16M4 12h16M4 18h16"/></>,
    lock: <><rect x="5" y="10" width="14" height="11" rx="2"/><path d="M8 10V6a4 4 0 0 1 8 0v4m-4 5v3"/></>,
    spark: <><path d="m12 2 2.8 7.2L22 12l-7.2 2.8L12 22l-2.8-7.2L2 12l7.2-2.8z"/></>,
    minus: <><path d="M5 12h14"/></>,
    sort: <><path d="M8 4v16m-4-4 4 4 4-4m4-12v16m-4-16 4-4 4 4"/></>,
    eye: <><path d="M2 12s4-7 10-7 10 7 10 7-4 7-10 7S2 12 2 12Z"/><circle cx="12" cy="12" r="3"/></>,
};
export type SymbolName = keyof typeof paths;

export function Icon({name,size=17}: {name:SymbolName,size?:number}) {
    return <svg width={size} height={size} viewBox="0 0 24 24" fill="none" stroke="currentColor"
          strokeWidth="1.65" strokeLinecap="round" strokeLinejoin="round" className="icon" aria-hidden="true">
          {paths[name]}</svg>
}

export function Logo() {
    return <div className="brand"><div className="brand-mark"><svg viewBox="0 0 36 36" aria-hidden="true">
        <path d="M6 11 18 4l12 7-12 7-12-7Z" fill="currentColor"/>
        <path d="m6 16 12 7 12-7v5l-12 7-12-7Z" fill="currentColor" opacity=".75"/>
        <path d="m6 25 12 7 12-7" stroke="currentColor" strokeWidth="3" fill="none"/>
    </svg></div><span>Dataverse<span className="brand-sub">STUDIO</span></span></div>
}
