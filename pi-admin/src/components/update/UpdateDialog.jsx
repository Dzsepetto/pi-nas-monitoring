
import { createPortal } from 'react-dom'
import { RefreshCw, Monitor, Server, LoaderCircle, X } from 'lucide-react'
import './style/updateDialog.css'

function VersionChange({ icon: Icon, label, current, latest }) {
    return (
        <div className="app-update-version">
            <div className="app-update-version-icon">
                <Icon size={21} />
            </div>

            <div className="app-update-version-content">
                <strong>{label}</strong>

                <div className="app-update-version-number">
                    v{current?.version ?? 'Unknown'}
                    <span>→</span>
                    v{latest?.version ?? current?.version ?? 'Unknown'}
                </div>

                {latest?.buildId && (
                    <small>Build: {latest.buildId}</small>
                )}
            </div>
        </div>
    )
}

function UpdateDialog({
    frontendVersion,
    backendVersion,
    latestFrontend,
    latestBackend,
    frontendUpdateAvailable,
    backendUpdateAvailable,
    serviceWorkerReady,
    updating,
    error,
    onClose,
    onUpdate
}) {
    const preparing = frontendUpdateAvailable && !serviceWorkerReady

    return createPortal(
        <div className="app-update-overlay">
            <section className="app-update-dialog" role="dialog" aria-modal="true" aria-labelledby="app-update-title">
                <button type="button" className="app-update-close" onClick={onClose} disabled={updating} aria-label="Close update dialog">
                    <X size={21} />
                </button>

                <div className="app-update-header-icon">
                    <RefreshCw size={29} />
                </div>

                <h2 id="app-update-title">
                    {frontendUpdateAvailable ? 'Update available' : 'Backend updated'}
                </h2>

                <p className="app-update-description">
                    {frontendUpdateAvailable
                        ? 'A new version of Pi NAS is available.'
                        : 'The server has been updated successfully.'}
                </p>

                <div className="app-update-versions">
                    {frontendUpdateAvailable && (
                        <VersionChange
                            icon={Monitor}
                            label="Frontend"
                            current={frontendVersion}
                            latest={latestFrontend}
                        />
                    )}

                    {backendUpdateAvailable && (
                        <VersionChange
                            icon={Server}
                            label="Backend"
                            current={backendVersion}
                            latest={latestBackend}
                        />
                    )}
                </div>

                {preparing && (
                    <div className="app-update-preparing" role="status">
                        <LoaderCircle size={17} className="app-update-spinner" />
                        Preparing update...
                    </div>
                )}

                {error && (
                    <div className="app-update-error" role="alert">
                        {error}
                    </div>
                )}

                <div className="app-update-actions">
                    <button type="button" className="app-update-later" onClick={onClose} disabled={updating}>
                        Later
                    </button>

                    <button type="button" className="app-update-confirm" onClick={onUpdate} disabled={updating}>
                        {updating && <LoaderCircle size={17} className="app-update-spinner" />}

                        {updating
                            ? 'Updating...'
                            : frontendUpdateAvailable
                                ? 'Update now'
                                : 'OK'}
                    </button>
                </div>
            </section>
        </div>,
        document.body
    )
}

export default UpdateDialog
