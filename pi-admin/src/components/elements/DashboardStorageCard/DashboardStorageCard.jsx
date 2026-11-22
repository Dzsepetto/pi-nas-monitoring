
import { useNavigate } from 'react-router-dom'
import { useTranslation } from 'react-i18next'
import './DashboardStorageCard.css'

function DashboardStorageCard({ drive }) {
  const navigate = useNavigate()
  const { t } = useTranslation()

  function openDetails() {
    navigate(`/storage/${encodeURIComponent(drive.uuid)}`)
  }

  function formatBytes(bytes) {
    if (bytes == null || !Number.isFinite(bytes) || bytes < 0) {
      return '–'
    }

    if (bytes === 0) return '0 B'

    const units = ['B', 'KB', 'MB', 'GB', 'TB', 'PB']
    const index = Math.min(
      Math.floor(Math.log(bytes) / Math.log(1024)),
      units.length - 1
    )

    return `${(bytes / 1024 ** index).toFixed(2)} ${units[index]}`
  }

  function getPowerState() {
    if (!drive.isConnected) {
      return {
        label: t('storage.notConnected'),
        className: 'inactive'
      }
    }

    if (!drive.isMounted) {
      return {
        label: t('storage.notMounted'),
        className: 'inactive'
      }
    }

    switch (drive.powerState?.toLowerCase()) {
      case 'active':
      case 'active/idle':
        return {
          label: t('storage.active'),
          className: 'active'
        }

      case 'standby':
        return {
          label: 'Standby',
          className: 'standby'
        }

      default:
        return {
          label: t('storage.notAvailable'),
          className: 'unknown'
        }
    }
  }

  const powerState = getPowerState()

  return (
    <article
      className="dashboard-storage-card panel"
      role="link"
      tabIndex={0}
      onClick={openDetails}
      onKeyDown={(event) => {
        if (event.key === 'Enter' || event.key === ' ') {
          event.preventDefault()
          openDetails()
        }
      }}
      aria-label={`${drive.displayName} - ${t('storageDetail.title')}`}
    >
      <div className="dashboard-storage-header">
        <h3>{drive.displayName}</h3>

        <span className={`badge ${drive.isMounted ? 'active' : 'inactive'}`}>
          {drive.isMounted ? t('storage.active') : t('storage.notMounted')}
        </span>
      </div>

      <div className="dashboard-storage-info">
        <div>
          <span>Power state</span>
          <strong className={`power-state ${powerState.className}`}>
            {powerState.label}
          </strong>
        </div>

        <div>
          <span>{t('dashboard.total-space')}</span>
          <strong>{formatBytes(drive.totalBytes)}</strong>
        </div>

        <div>
          <span>{t('storage.used')}</span>
          <strong>{formatBytes(drive.usedBytes)}</strong>
        </div>
      </div>
    </article>
  )
}

export default DashboardStorageCard
