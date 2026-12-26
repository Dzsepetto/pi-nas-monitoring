import { useEffect, useId, useRef, useState } from 'react'
import { RefreshCw } from 'lucide-react'
import { useTranslation } from 'react-i18next'
import { getStoragePower, updateStoragePower } from '../../../../api/storageApi'
import './StoragePowerWidget.css'

const POLL_INTERVAL = 30000
const DEFAULT_TIMEOUT = 1800
const IDLE_TIMEOUTS = [300, 600, 900, 1800, 3600, 7200]

function StoragePowerWidget({ uuid, diagnosticsBusy = false }) {
    const { t, i18n } = useTranslation()
    const switchLabelId = useId()
    const timeoutId = useId()
    const [power, setPower] = useState(null)
    const [checking, setChecking] = useState(true)
    const [saving, setSaving] = useState(false)
    const [loadError, setLoadError] = useState(null)
    const [saveError, setSaveError] = useState(null)
    const [refreshVersion, setRefreshVersion] = useState(0)
    const [lastEnabledTimeout, setLastEnabledTimeout] = useState(DEFAULT_TIMEOUT)
    const savingRef = useRef(false)
    const mountedRef = useRef(false)

    useEffect(() => {
        mountedRef.current = true
        return () => { mountedRef.current = false }
    }, [])

    useEffect(() => {
        if (saving || diagnosticsBusy) {
            setChecking(false)
            return
        }

        let disposed = false
        let controller = null
        let timer = null

        function clearPending() {
            clearTimeout(timer)
            timer = null
            controller?.abort()
            controller = null
        }

        async function poll() {
            if (disposed || savingRef.current ||
                document.visibilityState !== 'visible' || controller) return

            const request = new AbortController()
            controller = request
            setChecking(true)

            try {
                const data = await getStoragePower(uuid, request.signal)

                if (disposed || request.signal.aborted || savingRef.current) return

                if (!data || data.uuid?.toLowerCase() !== uuid.toLowerCase()) {
                    throw new Error('Invalid storage power response.')
                }

                if (IDLE_TIMEOUTS.includes(data.idleTimeoutSeconds)) {
                    setLastEnabledTimeout(data.idleTimeoutSeconds)
                }

                setPower(data)
                setLoadError(null)
            } catch (error) {
                if (!disposed && !request.signal.aborted && !savingRef.current) {
                    setLoadError(error.message)
                }
            } finally {
                if (controller === request) {
                    controller = null

                    if (!disposed && !savingRef.current) {
                        setChecking(false)
                        if (document.visibilityState === 'visible') {
                            timer = setTimeout(poll, POLL_INTERVAL)
                        }
                    }
                }
            }
        }

        function handleVisibility() {
            clearPending()

            if (document.visibilityState === 'visible') {
                poll()
            } else {
                setChecking(false)
            }
        }

        document.addEventListener('visibilitychange', handleVisibility)
        if (document.visibilityState === 'visible') poll()
        else setChecking(false)

        return () => {
            disposed = true
            clearPending()
            document.removeEventListener('visibilitychange', handleVisibility)
        }
    }, [uuid, saving, diagnosticsBusy, refreshVersion])

    const supported = power?.isSupported === true
    const timeout = power?.idleTimeoutSeconds
    const validTimeout = timeout === 0 || IDLE_TIMEOUTS.includes(timeout)
    const enabled = supported && validTimeout && timeout > 0
    const controlsDisabled = saving || diagnosticsBusy || !supported ||
        !validTimeout || Boolean(loadError) || !power?.serviceRunning

    async function applyTimeout(seconds) {
        if (savingRef.current || controlsDisabled ||
            (seconds !== 0 && !IDLE_TIMEOUTS.includes(seconds))) return
        if (seconds === timeout) return

        savingRef.current = true
        setSaving(true)
        setSaveError(null)

        try {
            const data = await updateStoragePower(uuid, seconds)

            if (!data || data.uuid?.toLowerCase() !== uuid.toLowerCase() ||
                data.isSupported !== true || data.idleTimeoutSeconds !== seconds) {
                throw new Error('Invalid storage power response.')
            }

            if (!mountedRef.current) return

            if (IDLE_TIMEOUTS.includes(data.idleTimeoutSeconds)) {
                setLastEnabledTimeout(data.idleTimeoutSeconds)
            }

            setPower(data)
            setLoadError(null)
        } catch (error) {
            if (mountedRef.current) {
                setSaveError(error.message)
                // A failed HTTP response does not prove that the server did not apply the change.
                // Keep controls disabled until the next successful GET.
                setLoadError(error.message)
            }
        } finally {
            savingRef.current = false
            if (mountedRef.current) setSaving(false)
        }
    }

    const state = power?.powerState?.toLowerCase()
    const stateKey = state === 'active' || state === 'active/idle'
        ? 'active'
        : state === 'standby' ? 'standby' : 'unknown'
    const checkedAt = power?.powerStateCheckedAt
        ? new Date(power.powerStateCheckedAt)
        : null
    const formattedDate = checkedAt && !Number.isNaN(checkedAt.getTime())
        ? checkedAt.toLocaleString(i18n.resolvedLanguage || i18n.language)
        : '–'

    return (
        <section className="storage-power-widget" aria-busy={saving}>
            <div className="storage-power-header">
                <h3>{t('storagePower.title')}</h3>
                <button
                    className="storage-power-refresh"
                    type="button"
                    disabled={checking || saving || diagnosticsBusy}
                    onClick={() => setRefreshVersion(previous => previous + 1)}
                    aria-label={t('storage.refresh')}
                    title={t('storage.refresh')}
                >
                    <RefreshCw size={17} className={checking ? 'storage-power-spinner' : ''} />
                </button>
            </div>

            {!power && checking && <p className="storage-power-muted">{t('storage.loading')}</p>}

            {loadError && loadError !== saveError && (
                <p className="storage-power-error" role="alert">
                    {t('storagePower.loadFailed')}: {loadError}
                </p>
            )}
            {saveError && (
                <p className="storage-power-error" role="alert">
                    {t('storagePower.saveFailed')}: {saveError}
                </p>
            )}

            {power && !supported && (
                <p className="storage-power-muted">{t('storagePower.unsupported')}</p>
            )}

            {supported && (
                <>
                    <div className="storage-power-row">
                        <span>{t('storage.powerState')}</span>
                        <strong className={`storage-power-badge ${loadError ? 'unknown' : stateKey}`}>
                            {t(`storage.${stateKey}`)}
                            {loadError && ` · ${t('storagePower.lastKnown')}`}
                        </strong>
                    </div>

                    <p className="storage-power-checked">
                        {t('storagePower.checkedAt')}: {formattedDate}
                    </p>

                    {power.powerStateError && (
                        <p className="storage-power-error" role="alert">
                            {t('storagePower.stateFailed')}: {power.powerStateError}
                        </p>
                    )}

                    <div className="storage-power-row">
                        <span id={switchLabelId}>{t('storagePower.automaticStandby')}</span>
                        <button
                            type="button"
                            role="switch"
                            aria-checked={enabled}
                            aria-labelledby={switchLabelId}
                            disabled={controlsDisabled}
                            className={`storage-power-switch ${enabled ? 'enabled' : ''}`}
                            onClick={() => applyTimeout(enabled ? 0 : lastEnabledTimeout)}
                        >
                            <span>{validTimeout ? t(enabled ? 'storagePower.on' : 'storagePower.off') : '–'}</span>
                            <span className="storage-power-switch-track" aria-hidden="true" />
                        </button>
                    </div>

                    <div className="storage-power-row">
                        <label htmlFor={timeoutId}>{t('storagePower.idleTimeout')}</label>
                        <select
                            id={timeoutId}
                            value={enabled ? timeout : lastEnabledTimeout}
                            disabled={controlsDisabled || !enabled}
                            onChange={event => applyTimeout(Number(event.target.value))}
                        >
                            {IDLE_TIMEOUTS.map(seconds => (
                                <option key={seconds} value={seconds}>
                                    {t('storagePower.minutes', { count: seconds / 60 })}
                                </option>
                            ))}
                        </select>
                    </div>

                    <div className="storage-power-row">
                        <span>{t('storagePower.service')}</span>
                        <strong className={`storage-power-badge ${loadError ? 'unknown' : power.serviceRunning ? 'active' : 'failed'}`}>
                            {loadError ? t('storage.unknown') : t(power.serviceRunning ? 'service.running' : 'service.not-running')}
                        </strong>
                    </div>

                    {saving && <p className="storage-power-muted" role="status">{t('storagePower.saving')}</p>}
                    {diagnosticsBusy && <p className="storage-power-muted">{t('storagePower.diagnosticsBusy')}</p>}
                    {!power.serviceRunning && <p className="storage-power-error">{t('storagePower.serviceStopped')}</p>}
                    <p className="storage-power-muted">{t('storagePower.restartNotice')}</p>
                </>
            )}
        </section>
    )
}

export default StoragePowerWidget
