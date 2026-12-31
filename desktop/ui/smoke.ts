import {invoke, type DesktopState} from './host'

// Only the host's isolated startup check sets automation. Never dispatch a connection or a trace read.
export async function smoke(initial: DesktopState) {
    if (!initial.automation) return
    const checks: string[] = []
    const settle = () => new Promise<void>(done => requestAnimationFrame(() => requestAnimationFrame(() => done())))
    const check = (name: string, result: unknown) => {
        if (!result) throw new Error(name)
        checks.push(name)
    }
    try {
        check('emptySession', initial.active == null && initial.workspaces.length === 0 &&
            document.querySelector('[data-test=landing]') &&
            document.querySelector('[data-test=candidate]')?.textContent === initial.candidate &&
            !document.querySelector('.d-active, .execution-inspector'))
        check('noCredentials', !initial.liveConfigured && !initial.canSignIn && !initial.canUseApplication &&
            !initial.environments?.length && !initial.selectedEnvironmentId && !initial.remembered && !initial.savedEnvironment && !initial.environmentName && !initial.savedEnvironmentName &&
            !document.querySelector('input, textarea') &&
            !Object.keys(initial).some(key => /password|secret|token|credential|privatekey/i.test(key)))
        const setup = document.querySelector<HTMLDetailsElement>('[data-test=setup] details')
        const instructions = setup?.querySelector('summary')
        instructions?.click()
        await settle()
        check('setupGuidance', setup?.open && setup.querySelector('code')?.textContent?.includes('AuthType=OAuth'))
        instructions?.click()
        check('signInDisabled', document.querySelector<HTMLButtonElement>('[data-test=connection-string]')?.disabled &&
            !document.querySelector('[data-test=sign-in]'))
        const theme = document.documentElement.dataset.theme
        const toggle = document.querySelector<HTMLButtonElement>('button[aria-label="Toggle colour theme"]')
        toggle?.click()
        await settle()
        const changed = document.documentElement.dataset.theme !== theme
        toggle?.click()
        await settle()
        check('themeToggle', changed && document.documentElement.dataset.theme === theme)
        const zoom = (key: string) => window.dispatchEvent(new KeyboardEvent('keydown', {key, ctrlKey: true}))
        zoom('+')
        await settle()
        const larger = document.body.style.zoom === '1.25'
        zoom('0')
        await settle()
        check('zoomControls', larger && document.body.style.zoom === '1')
    } catch {
        return invoke('finish', {error: 'startupControls', checks})
    }
    return invoke('finish', {checks})
}
