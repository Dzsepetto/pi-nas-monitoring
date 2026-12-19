import { useEffect, useState } from 'react'
import { RefreshCw, Database, LoaderCircle } from 'lucide-react'
import {
    getPhotoSyncStatus,
    startQuickSync,
    startFullSync,
    cancelPhotoSync
} from '../api/photoSyncApi'
import './style/photoSyncPage.css'

const formatDate = value => value
    ? new Date(value).toLocaleString()
    : 'Never'

function PhotoSyncPage() {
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
        ['Pending changes', status?.pendingChanges],
        ['Added photos', status?.addedPhotos],
        ['Updated photos', status?.updatedPhotos],
        ['Deleted photos', status?.deletedPhotos],
        ['Skipped photos', status?.skippedPhotos],
        ['Failed photos', status?.failedPhotos],
        ['Generated thumbnails', status?.generatedThumbnails],
        ['Generated previews', status?.generatedPreviews],
        ['Failed thumbnails', status?.failedThumbnails],
        ['Failed previews', status?.failedPreviews]
    ]

    return (
        <div className="photo-sync-page">
            <h1>Photo Sync</h1>

            <section className="sync-card">
                <div className="sync-actions">
                    <button
                        type="button"
                        disabled={disabled || status?.requiresFullScan}
                        onClick={() => runAction(startQuickSync)}
                    >
                        <RefreshCw size={18} /> Quick Sync
                    </button>
                    <button
                        type="button"
                        disabled={disabled}
                        onClick={() => runAction(startFullSync)}
                    >
                        <Database size={18} /> Full Sync
                    </button>
                    {running && (
                        <button
                            type="button"
                            className="sync-cancel"
                            disabled={busy || !!statusError}
                            onClick={() => runAction(cancelPhotoSync)}
                        >
                            Cancel
                        </button>
                    )}
                </div>

                {status?.requiresFullScan && (
                    <p className="sync-warning">
                        Full Sync required: {status.fullScanReason || 'Library reconciliation needed.'}
                    </p>
                )}

                {actionError && <p role="alert" className="sync-error">{actionError}</p>}
                {statusError && <p role="alert" className="sync-error">{statusError}</p>}

                <div className="sync-status" role="status">
                    {(running || busy) && <LoaderCircle className="sync-spinner" size={20} />}
                    <strong>{busy ? 'Please wait...' : status?.status ?? 'Loading status...'}</strong>
                    {status?.mode && <span>· {status.mode}</span>}
                </div>

                <progress max={100} value={running && total === 0 ? undefined : progress} />
                <p className="sync-muted">
                    {processed.toLocaleString()} / {total.toLocaleString()} changes processed
                    {total > 0 && ` · ${progress}%`}
                </p>
                {running && status?.currentFile && (
                    <p className="sync-current-file">{status.currentFile}</p>
                )}
                {status?.error && <p className="sync-error">{status.error}</p>}
            </section>

            <section className="sync-stats">
                {stats.map(([label, value]) => (
                    <div className="sync-card sync-stat" key={label}>
                        <span>{label}</span>
                        <strong>{value == null ? '—' : value.toLocaleString()}</strong>
                    </div>
                ))}
            </section>

            <section className="sync-card sync-history">
                <h2>Synchronization information</h2>
                <p>Last Sync: {status ? formatDate(status.lastSyncAt) : '—'}</p>
                <p>Last Full Sync: {status ? formatDate(status.lastFullScanAt) : '—'}</p>
                <p>Started: {status?.startedAt ? formatDate(status.startedAt) : '—'}</p>
                <p>Finished: {status?.finishedAt ? formatDate(status.finishedAt) : '—'}</p>
                <p>Cache scan: {status?.cacheScanStatus ?? '—'}</p>
                <p>Orphaned cache files: {status?.orphanedCacheFiles?.toLocaleString() ?? '—'}</p>
                {status?.cacheScanError && <p className="sync-error">{status.cacheScanError}</p>}
            </section>
        </div>
    )
}

export default PhotoSyncPage
