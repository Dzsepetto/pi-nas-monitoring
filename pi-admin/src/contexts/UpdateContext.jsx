
import { createContext, useCallback, useEffect, useRef, useState } from 'react'
import { APP_VERSION } from '../utils/appVersion'
import { getFrontendVersion, getBackendVersion } from '../api/versionApi'
import { SW_UPDATE_EVENT, checkServiceWorkerUpdate, isServiceWorkerUpdateAvailable, applyServiceWorkerUpdate } from '../utils/serviceWorker'
import UpdateDialog from '../components/update/UpdateDialog'

export const UpdateContext = createContext(null)

const CHECK_INTERVAL = 5 * 60 * 1000
const BACKEND_STORAGE_KEY = 'pi-backend-version'

function getSavedBackendVersion() {
    try {
        return JSON.parse(localStorage.getItem(BACKEND_STORAGE_KEY))
    } catch {
        return null
    }
}

export function UpdateProvider({ children }) {
    const [backendVersion, setBackendVersion] = useState(getSavedBackendVersion)
    const [latestFrontend, setLatestFrontend] = useState(null)
    const [latestBackend, setLatestBackend] = useState(null)
    const [serviceWorkerReady, setServiceWorkerReady] = useState(isServiceWorkerUpdateAvailable)
    const [checking, setChecking] = useState(false)
    const [updating, setUpdating] = useState(false)
    const [dialogOpen, setDialogOpen] = useState(false)
    const [toast, setToast] = useState(null)
    const [updateError, setUpdateError] = useState(null)

    const checkingRef = useRef(false)
    const dismissedUpdateRef = useRef(null)
    const toastTimeoutRef = useRef(null)
    const lastCheckRef = useRef(0)

    const frontendUpdateAvailable = Boolean(latestFrontend && latestFrontend.buildId !== APP_VERSION.buildId)
    const backendUpdateAvailable = Boolean(latestBackend && backendVersion && latestBackend.buildId !== backendVersion.buildId)
    const updateAvailable = frontendUpdateAvailable || backendUpdateAvailable || serviceWorkerReady

    const showToast = useCallback((message) => {
        clearTimeout(toastTimeoutRef.current)
        setToast(message)
        toastTimeoutRef.current = setTimeout(() => setToast(null), 3500)
    }, [])

    const checkForUpdates = useCallback(async (manual = false) => {
        if (checkingRef.current) return

        if (!navigator.onLine) {
            if (manual) showToast('No internet connection.')
            return
        }

        if (!manual && Date.now() - lastCheckRef.current < 15000) return

        checkingRef.current = true
        lastCheckRef.current = Date.now()
        setChecking(true)

        try {
            const [frontendResult, backendResult, workerResult] = await Promise.allSettled([
                getFrontendVersion(AbortSignal.timeout(10000)),
                getBackendVersion(AbortSignal.timeout(10000)),
                checkServiceWorkerUpdate()
            ])

            console.log('Frontend version check:', frontendResult)
            console.log('Backend version check:', backendResult)
            console.log('Service Worker check:', workerResult)

            let frontendChanged = false
            let backendChanged = false

            const workerReady = isServiceWorkerUpdateAvailable()

            setServiceWorkerReady(workerReady)

            if (workerResult.status === 'rejected') {
                setUpdateError(workerResult.reason?.message || 'Service Worker update check failed.')
            } else {
                setUpdateError(null)
            }

            if (frontendResult.status === 'fulfilled') {
                const frontend = frontendResult.value

                setLatestFrontend(frontend)
                frontendChanged = frontend.buildId !== APP_VERSION.buildId
            }

            if (backendResult.status === 'fulfilled') {
                const backend = backendResult.value
                const savedBackend = getSavedBackendVersion()

                setLatestBackend(backend)

                if (!savedBackend) {
                    localStorage.setItem(BACKEND_STORAGE_KEY, JSON.stringify(backend))
                    setBackendVersion(backend)
                } else {
                    backendChanged = backend.buildId !== savedBackend.buildId
                }
            }

            if (frontendChanged || backendChanged || workerReady) {
                if (manual) {
                    dismissedUpdateRef.current = null
                    setDialogOpen(true)
                }
            } else if (manual) {
                const failed = [frontendResult, backendResult, workerResult].some(result => result.status === 'rejected')

                showToast(failed ? 'Unable to check all updates.' : "You're up to date!")
            }
        } catch (error) {
            console.error('Update check failed:', error)

            if (manual) showToast('Update check failed.')
        } finally {
            checkingRef.current = false
            setChecking(false)
        }
    }, [showToast])

    useEffect(() => {
        const handleWorkerUpdate = () => {
            setServiceWorkerReady(isServiceWorkerUpdateAvailable())
        }

        const handleVisibility = () => {
            if (document.visibilityState === 'visible') {
                checkForUpdates()
            }
        }

        const handleResume = () => checkForUpdates()

        window.addEventListener(SW_UPDATE_EVENT, handleWorkerUpdate)
        window.addEventListener('focus', handleResume)
        window.addEventListener('pageshow', handleResume)
        window.addEventListener('online', handleResume)
        document.addEventListener('visibilitychange', handleVisibility)

        setServiceWorkerReady(isServiceWorkerUpdateAvailable())

        checkForUpdates()

        const interval = setInterval(() => {
            if (document.visibilityState === 'visible') {
                checkForUpdates()
            }
        }, CHECK_INTERVAL)

        return () => {
            clearInterval(interval)
            clearTimeout(toastTimeoutRef.current)

            window.removeEventListener(SW_UPDATE_EVENT, handleWorkerUpdate)
            window.removeEventListener('focus', handleResume)
            window.removeEventListener('pageshow', handleResume)
            window.removeEventListener('online', handleResume)
            document.removeEventListener('visibilitychange', handleVisibility)
        }
    }, [checkForUpdates])

    const updateKey = [
        frontendUpdateAvailable ? latestFrontend.buildId : '',
        backendUpdateAvailable ? latestBackend.buildId : '',
        serviceWorkerReady && !frontendUpdateAvailable ? 'sw-ready' : ''
    ].join('|')

    useEffect(() => {
        if (!updateAvailable) return

        if (dismissedUpdateRef.current !== updateKey) {
            setDialogOpen(true)
        }
    }, [updateAvailable, updateKey])

    function acknowledgeBackend() {
        if (!latestBackend) return

        localStorage.setItem(BACKEND_STORAGE_KEY, JSON.stringify(latestBackend))
        setBackendVersion(latestBackend)
    }

    function dismissUpdate() {
        dismissedUpdateRef.current = updateKey
        setDialogOpen(false)
        setUpdateError(null)
    }

    async function applyUpdate() {
        if (updating) return

        setUpdating(true)
        setUpdateError(null)

        try {
            if (frontendUpdateAvailable || serviceWorkerReady) {
                const ready = isServiceWorkerUpdateAvailable() || await checkServiceWorkerUpdate()

                setServiceWorkerReady(ready)

                if (!ready) {
                    throw new Error('The new Service Worker is not available. Please check for updates again.')
                }

                acknowledgeBackend()
                await applyServiceWorkerUpdate()
            } else {
                acknowledgeBackend()
                setDialogOpen(false)
                showToast('Backend update acknowledged.')
            }
        } catch (error) {
            console.error('Update failed:', error)
            setUpdateError(error.message || 'Unable to apply the update.')
        } finally {
            setUpdating(false)
        }
    }

    return (
        <UpdateContext.Provider value={{
            frontendVersion: APP_VERSION,
            backendVersion: latestBackend ?? backendVersion,
            latestFrontend,
            latestBackend,
            frontendUpdateAvailable,
            backendUpdateAvailable,
            updateAvailable,
            serviceWorkerReady,
            checking,
            updating,
            checkForUpdates
        }}>
            {children}

            {dialogOpen && updateAvailable && (
                <UpdateDialog
                    frontendVersion={APP_VERSION}
                    backendVersion={backendVersion}
                    latestFrontend={latestFrontend}
                    latestBackend={latestBackend}
                    frontendUpdateAvailable={frontendUpdateAvailable || serviceWorkerReady}
                    backendUpdateAvailable={backendUpdateAvailable}
                    serviceWorkerReady={serviceWorkerReady}
                    updating={updating}
                    error={updateError}
                    onClose={dismissUpdate}
                    onUpdate={applyUpdate}
                />
            )}

            {toast && (
                <div className="app-update-toast" role="status">
                    {toast}
                </div>
            )}
        </UpdateContext.Provider>
    )
}
