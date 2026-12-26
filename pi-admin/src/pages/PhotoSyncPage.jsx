import { useEffect, useState } from 'react'
import { RefreshCw, Database, LoaderCircle } from 'lucide-react'
import { useTranslation } from 'react-i18next'
import Topbar from '../components/elements/TopBar/Topbar'
import {
    getPhotoSyncStatus,
    startQuickSync,
    startFullSync,
    cancelPhotoSync
} from '../api/photoSyncApi'
import './style/photoSyncPage.css'

const messageKeys = {
    "Initial synchronization": "initialSync",
    "API restarted": "apiRestarted",
    "Photo library configuration changed": "configChanged",
    "Photo watcher disabled": "watcherDisabled",
    "Photo storage mount changed or became unavailable": "mountChanged",
    "Photo storage unavailable": "storageUnavailableWatcher",
    "Photo watcher started or restarted": "watcherRestarted",
    "Failed to start photo watcher": "watcherStartFailed",
    "Watcher error or directory structure changed": "watcherError",
    "Full synchronization in progress.": "fullInProgress",
    "Mass deletion detected during quick synchronization.": "massDeletionQuick",
    "Photo library appears to be empty.": "emptyLibrary",
    "Automatic deletion limit reached during quick synchronization.": "deletionLimitQuick",
    "Photo storage changed during synchronization.": "storageChanged",
    "Automatic deletion limit exceeded.": "deletionLimit",
    "Deletion blocked because the photo library appears to be empty.": "emptyLibraryBlocked",
    "Some photos could not be processed.": "someFailed",
    "Photo library is disabled.": "libraryDisabled",
    "Photo storage is unavailable.": "storageUnavailable",
    "Configured directory does not exist.": "directoryMissing",
    "Storage is not mounted.": "storageNotMounted",
    "Unable to validate storage.": "storageValidationFailed",
    "Photo storage path does not match the configured photo services.": "storagePathMismatch",
    "Photo synchronization is not running.": "notRunning",
    "Photo synchronization cannot be started.": "cannotStart",
    "Authentication required.": "authRequired",
    "Session expired. Please log in again.": "sessionExpired",
    "API error.": "apiError",
    "Failed to fetch": "networkError",
    "Load failed": "networkErrorSafari",
    "A new full scan was requested during synchronization.": "newScanRequested",
    "Thumbnail generation failed.": "thumbnailFailed",
    "Preview generation failed.": "previewFailed",
    "API hiba történt.": "apiError"
}


function PhotoSyncPage() {
    const { t, i18n } = useTranslation()
    const locale = i18n.resolvedLanguage?.startsWith('hu') ? 'hu-HU' : 'en-US'
    const formatNumber = value => value == null ? '—' : value.toLocaleString(locale)
    const formatDate = value => value
        ? new Date(value).toLocaleString(locale)
        : t('photoSync.never')

    function translateMessage(message) {
        if (!message) return ''

        if (Object.hasOwn(messageKeys, message)) {
            return t(`photoSync.messages.${messageKeys[message]}`)
        }

        const massDeletion = message.match(/^Mass deletion detected: (\d+) photos\.$/)
        if (massDeletion) {
            return t('photoSync.messages.massDeletion', { countFormatted: formatNumber(Number(massDeletion[1])) })
        }

        const blockedDeletion = message.match(/^Automatic deletion blocked for (\d+) photos\.$/)
        if (blockedDeletion) {
            return t('photoSync.messages.deletionBlocked', { countFormatted: formatNumber(Number(blockedDeletion[1])) })
        }

        const operation = message.match(/^Another photo operation is already running: (.+)\.$/)
        if (operation) {
            return t('photoSync.messages.otherOperation', { operation: operation[1] })
        }

        // Preserve unexpected backend diagnostics instead of hiding them.
        return message
    }

    const translateStatus = value => value
        ? t(`photoSync.status.${value}`, { defaultValue: value })
        : '—'

    const translateMode = value => t(`photoSync.mode.${value}`, { defaultValue: value })

    const [status, setStatus] = useState(null)
    const [busy, setBusy] = useState(false)
    const [statusError, setStatusError] = useState(null)
    const [actionError, setActionError] = useState(null)

    useEffect(() => {
        if (busy) return

        const controller = new AbortController()
        let timer

        async function poll() {
            let delay = 5000

            try {
                const data = await getPhotoSyncStatus(controller.signal)

                if (controller.signal.aborted) return

                setStatus(data)
                setStatusError(null)
                delay = data.isRunning ? 1500 : 5000
            } catch (err) {
                if (controller.signal.aborted) return
                setStatusError(err.message)
            } finally {
                if (!controller.signal.aborted) {
                    timer = setTimeout(poll, delay)
                }
            }
        }

        poll()

        return () => {
            controller.abort()
            clearTimeout(timer)
        }
    }, [busy])

    async function runAction(action) {
        if (busy) return

        setBusy(true)
        setActionError(null)

        try {
            await action()
        } catch (err) {
            setActionError(err.message)
        } finally {
            setStatus(null)
            setBusy(false)
        }
    }

    const running = status?.isRunning
    const disabled = busy || !status || !!statusError || running
    const total = status?.totalChanges ?? 0
    const processed = status?.processedChanges ?? 0
    const progress = total > 0
        ? Math.min(100, Math.round(processed / total * 100))
        : status?.status === 'Completed' ? 100 : 0

    const stats = [
        ['pendingChanges', status?.pendingChanges],
        ['addedPhotos', status?.addedPhotos],
        ['updatedPhotos', status?.updatedPhotos],
        ['deletedPhotos', status?.deletedPhotos],
        ['skippedPhotos', status?.skippedPhotos],
        ['failedPhotos', status?.failedPhotos],
        ['generatedThumbnails', status?.generatedThumbnails],
        ['generatedPreviews', status?.generatedPreviews],
        ['failedThumbnails', status?.failedThumbnails],
        ['failedPreviews', status?.failedPreviews]
    ]

    return (
        <div className="photo-sync-page">
            <Topbar
                title={t('photoSync.title')}
                subtitle={t('photoSync.sub-title')}
            />

            <section className="sync-card">
                <div className="sync-actions">
                    <button
                        type="button"
                        disabled={disabled || status?.requiresFullScan}
                        onClick={() => runAction(startQuickSync)}
                    >
                        <RefreshCw size={18} /> {t('photoSync.quickSync')}
                    </button>
                    <button
                        type="button"
                        disabled={disabled}
                        onClick={() => runAction(startFullSync)}
                    >
                        <Database size={18} /> {t('photoSync.fullSync')}
                    </button>
                    {running && (
                        <button
                            type="button"
                            className="sync-cancel"
                            disabled={busy || !!statusError}
                            onClick={() => runAction(cancelPhotoSync)}
                        >
                            {t('photoSync.cancel')}
                        </button>
                    )}
                </div>

                {status?.requiresFullScan && (
                    <p className="sync-warning">
                        {t('photoSync.fullScanRequired', { reason: status.fullScanReason ? translateMessage(status.fullScanReason) : t('photoSync.libraryReconciliation') })}
                    </p>
                )}

                {actionError && <p role="alert" className="sync-error">{translateMessage(actionError)}</p>}
                {statusError && <p role="alert" className="sync-error">{translateMessage(statusError)}</p>}

                <div className="sync-status" role="status">
                    {(running || busy) && <LoaderCircle className="sync-spinner" size={20} />}
                    <strong>{busy ? t('photoSync.pleaseWait') : status?.status ? translateStatus(status.status) : t('photoSync.loadingStatus')}</strong>
                    {status?.mode && <span>· {translateMode(status.mode)}</span>}
                </div>

                <progress aria-label={t('photoSync.title')} max={100} value={running && total === 0 ? undefined : progress} />
                <p className="sync-muted">
                    {t('photoSync.progress', { processed: formatNumber(processed), total: formatNumber(total) })}
                    {total > 0 && ` · ${(progress / 100).toLocaleString(locale, { style: 'percent' })}`}
                </p>
                {running && status?.currentFile && (
                    <p className="sync-current-file">{status.currentFile}</p>
                )}
                {status?.error && <p className="sync-error">{translateMessage(status.error)}</p>}
            </section>

            <section className="sync-stats">
                {stats.map(([label, value]) => (
                    <div className="sync-card sync-stat" key={label}>
                        <span>{t(`photoSync.stats.${label}`)}</span>
                        <strong>{formatNumber(value)}</strong>
                    </div>
                ))}
            </section>

            <section className="sync-card sync-history">
                <h2>{t('photoSync.history')}</h2>
                <p>{t('photoSync.lastSync')}: {status ? formatDate(status.lastSyncAt) : '—'}</p>
                <p>{t('photoSync.lastFullSync')}: {status ? formatDate(status.lastFullScanAt) : '—'}</p>
                <p>{t('photoSync.started')}: {status?.startedAt ? formatDate(status.startedAt) : '—'}</p>
                <p>{t('photoSync.finished')}: {status?.finishedAt ? formatDate(status.finishedAt) : '—'}</p>
                <p>{t('photoSync.cacheScan')}: {translateStatus(status?.cacheScanStatus)}</p>
                <p>{t('photoSync.orphanedCacheFiles')}: {formatNumber(status?.orphanedCacheFiles)}</p>
                {status?.cacheScanError && <p className="sync-error">{translateMessage(status.cacheScanError)}</p>}
            </section>
        </div>
    )
}

export default PhotoSyncPage
