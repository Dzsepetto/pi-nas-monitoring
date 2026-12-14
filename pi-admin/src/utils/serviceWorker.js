import { registerSW } from 'virtual:pwa-register'

let registration = null
let registrationError = null
let updatePromise = null

const UPDATE_TIMEOUT = 30000

export const SW_UPDATE_EVENT = 'service-worker-update-available'

function notifyUpdateState() {
    window.dispatchEvent(new Event(SW_UPDATE_EVENT))
}

function watchWorker(worker) {
    if (!worker) return

    worker.addEventListener('statechange', () => {
        console.log('Service Worker state:', worker.state)
        notifyUpdateState()
    })
}

registerSW({
    immediate: true,

    onNeedRefresh() {
        notifyUpdateState()
    },

    onRegisteredSW(swUrl, swRegistration) {
        registration = swRegistration ?? null

        console.log('Service Worker registered:', swUrl)

        if (!registration) return

        watchWorker(registration.installing)

        registration.addEventListener('updatefound', () => {
            console.log('Service Worker update found.')
            watchWorker(registration.installing)
            notifyUpdateState()
        })

        notifyUpdateState()
    },

    onRegisterError(error) {
        registrationError = error
        console.error('Service Worker registration failed:', error)
        notifyUpdateState()
    }
})

export function isServiceWorkerUpdateAvailable() {
    return Boolean(registration?.waiting)
}

async function waitForRegistration() {
    if (!window.isSecureContext) {
        throw new Error('Service Worker requires HTTPS.')
    }

    if (!('serviceWorker' in navigator)) {
        throw new Error('Service Worker is not supported.')
    }

    const deadline = Date.now() + UPDATE_TIMEOUT

    while (Date.now() < deadline) {
        if (registrationError) throw registrationError

        registration = registration ?? await navigator.serviceWorker.getRegistration()

        if (registration) return registration

        await new Promise(resolve => setTimeout(resolve, 250))
    }

    throw new Error('Service Worker registration timed out.')
}

async function performUpdateCheck() {
    const currentRegistration = await waitForRegistration()

    if (currentRegistration.waiting) return true

    await currentRegistration.update()

    const deadline = Date.now() + UPDATE_TIMEOUT

    while (Date.now() < deadline) {
        if (currentRegistration.waiting) {
            notifyUpdateState()
            return true
        }

        if (!currentRegistration.installing) return false

        await new Promise(resolve => setTimeout(resolve, 250))
    }

    throw new Error('Service Worker installation timed out.')
}

export async function checkServiceWorkerUpdate() {
    if (import.meta.env.DEV) return false

    if (updatePromise) return updatePromise

    updatePromise = performUpdateCheck()

    try {
        return await updatePromise
    } finally {
        updatePromise = null
    }
}

export async function applyServiceWorkerUpdate() {
    const currentRegistration = await waitForRegistration()
    const worker = currentRegistration.waiting

    if (!worker) {
        throw new Error('No Service Worker update is ready.')
    }

    await new Promise((resolve, reject) => {
        const timeout = setTimeout(() => {
            cleanup()
            reject(new Error('Service Worker activation timed out.'))
        }, UPDATE_TIMEOUT)

        function cleanup() {
            clearTimeout(timeout)
            navigator.serviceWorker.removeEventListener('controllerchange', handleControllerChange)
        }

        function handleControllerChange() {
            if (navigator.serviceWorker.controller !== worker) return

            cleanup()
            resolve()
        }

        navigator.serviceWorker.addEventListener('controllerchange', handleControllerChange)

        worker.postMessage({ type: 'SKIP_WAITING' })

        handleControllerChange()
    })

    window.location.reload()
}