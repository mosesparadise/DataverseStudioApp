import type {Session} from './contracts';

export class StudioError extends Error {
    readonly status: number;
    readonly code: string;

    constructor(status: number, code: string, message: string) {
        super(message);
        this.name = 'StudioError';
        this.status = status;
        this.code = code;
    }
}

export function reason(error: unknown) {
    return error instanceof Error ? error.message : 'The request did not complete. Try again.';
}

const tabKey = 'studio.tab';

export async function tabIdentity(): Promise<string> {
    if (!window.isSecureContext) throw new Error('Open Studio over HTTPS to establish a secure tab.');
    let tab = sessionStorage.getItem(tabKey) || crypto.randomUUID();
    // Browsers may copy sessionStorage on tab duplication. Keep one live document per tab ID.
    if (navigator.locks) {
        const claim = (key: string) => new Promise<boolean>((resolve, reject) => {
            navigator.locks.request('studio-' + key, {ifAvailable: true}, lock => {
                resolve(Boolean(lock));
                if (lock) return new Promise<void>(release => window.addEventListener('pagehide', () => release(), {once: true}));
            }).catch(reject);
        });
        if (!await claim(tab)) {
            tab = crypto.randomUUID();
            if (!await claim(tab)) throw new Error('Open Studio in a new browser tab.');
        }
    }
    sessionStorage.setItem(tabKey, tab);
    return tab;
}

export async function request<T>(tab: string, path: string, body?: object, csrf?: string, scope?: string, signal?: AbortSignal): Promise<T> {
    const headers: Record<string, string> = {'X-Studio-Tab': tab, Accept: 'application/json'};
    if (body) {
        if (!csrf) throw new Error('Reload the page to renew your session.');
        headers['Content-Type'] = 'application/json';
        headers['X-CSRF'] = csrf;
    }
    if (scope) headers['X-Studio-Scope'] = scope;
    const response = await fetch('/api/v1/' + path, {
        method: body ? 'POST' : 'GET',
        headers,
        credentials: 'same-origin',
        mode: 'same-origin',
        redirect: 'error',
        cache: 'no-store',
        signal,
        body: body ? JSON.stringify(body) : undefined
    });
    const data = response.headers.get('Content-Type')?.includes('json') ? await response.json() : undefined;
    if (!response.ok) throw new StudioError(response.status, data?.code || 'requestFailed',
        data?.message || (response.status === 401 ? 'Your session has expired. Sign in again.' : 'Studio could not finish this request.'));
    if (data === undefined && response.status !== 204) throw new Error('The Studio service returned an unexpected response.');
    return data as T;
}

export function session(tab: string, signal?: AbortSignal) {
    return request<Session>(tab, 'session', undefined, undefined, undefined, signal);
}

export function startChallenge(redirect: string) {
    const destination = new URL(redirect, location.origin);
    if (destination.origin !== location.origin || !destination.pathname.startsWith('/api/v1/auth/challenge/'))
        throw new Error('The sign-in address could not be validated.');
    window.location.assign(destination);
}
