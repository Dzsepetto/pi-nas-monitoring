
import { useNavigate } from 'react-router-dom'
import { useTranslation } from 'react-i18next'
import './StorageOverviewCard.css'

function StorageOverviewCard({ drive }) {
  const navigate = useNavigate()
  const { t } = useTranslation()

  const hasUsage = drive.totalBytes > 0 && drive.usedBytes != null
  const usedPercent = hasUsage
    ? Math.min(100, Math.max(0, drive.usedBytes / drive.totalBytes * 100))
    : null

  function formatBytes(bytes) {
    if (bytes == null || !Number.isFinite(bytes) || bytes < 0) return '–'
    if (bytes === 0) return '0 B'

    const units = ['B', 'KB', 'MB', 'GB', 'TB', 'PB']
    const index = Math.min(Math.floor(Math.log(bytes) / Math.log(1024)), units.length - 1)

    return `${(bytes / 1024 ** index).toFixed(2)} ${units[index]}`
  }

  function getPowerState() {
    if (!drive.isConnected) return t('storage.notConnected')
    if (!drive.isMounted) return t('storage.notMounted')

    switch (drive.powerState?.toLowerCase()) {
      case 'active':
      case 'active/idle':
        return t('storage.active')
      case 'standby':
        return t('storage.standby')
      default:
        return t('storage.unknown')
    }
  }

  function getPowerStateClass() {
    if (!drive.isConnected || !drive.isMounted) return 'inactive'

    switch (drive.powerState?.toLowerCase()) {
      case 'active':
      case 'active/idle':
        return 'active'
      case 'standby':
        return 'standby'
      default:
        return 'unknown'
    }
  }

  function openDetails() {
    navigate(`/storage/${encodeURIComponent(drive.uuid)}`)
  }

  return (
    <article
      className="panel storage-overview-card"
      role="link"
      tabIndex={0}
      onClick={openDetails}
      onKeyDown={(event) => {
        if (event.key === 'Enter' || event.key === ' ') {
          event.preventDefault()
          openDetails()
        }
      }}
    >
      <div className="storage-overview-header">
        <div>
          <h3>{drive.displayName}</h3>
          <p>{drive.mountPoint || drive.device || t('storage.noDevice')}</p>
        </div>

        <span className={`badge storage-power-state ${getPowerStateClass()}`}>
          {getPowerState()}
      </span>
      </div>

      <div className="storage-overview-main">
        <div className="storage-overview-chart">
          <svg viewBox="0 0 120 120" aria-hidden="true">
            <circle className="chart-bg" cx="60" cy="60" r="52" />

            {usedPercent !== null && (
              <circle
                className={`chart-progress ${usedPercent < 50 ? 'low' : usedPercent < 75 ? 'medium' : 'high'}`}
                cx="60"
                cy="60"
                r="52"
                style={{
                  strokeDasharray: `${usedPercent / 100 * 326.73} 326.73`
                }}
              />
            )}

            <text x="50%" y="50%" dominantBaseline="middle" textAnchor="middle">
              {usedPercent !== null ? `${usedPercent.toFixed(0)}%` : '–'}
            </text>
          </svg>

          <span>{t('storage.used')}</span>
        </div>

        <div className="storage-overview-info">
          <div>
            <span>{t('storage.used')}</span>
            <strong>{formatBytes(drive.usedBytes)}</strong>
          </div>

          <div>
            <span>{t('storage.total')}</span>
            <strong>{formatBytes(drive.totalBytes)}</strong>
          </div>

          <div>
            <span>{t('storage.powerState')}</span>
            <strong className={`storage-power-state ${getPowerStateClass()}`}>
              {getPowerState()}
            </strong>
          </div>

          <div>
            <span>{t('storage.device')}</span>
            <strong>{drive.device || '–'}</strong>
          </div>

          <div>
            <span>{t('storage.mountPoint')}</span>
            <strong>{drive.mountPoint || '–'}</strong>
          </div>
        </div>
      </div>
    </article>
  )
}

export default StorageOverviewCard
