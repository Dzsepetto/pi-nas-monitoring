
import { useNavigate } from 'react-router-dom'
import { useTranslation } from 'react-i18next'
import './DashboardStorageCard.css'

function DashboardStorageCard({ drive }) {
  const navigate = useNavigate()
  const { t } = useTranslation()

  function openDetails() {
    navigate(`/storage/${drive.uuid}`)
  }

  function formatBytes(bytes) {
    if (bytes == null) return '-'

    const tb = bytes / 1_000_000_000_000

    if (tb >= 1) return `${tb.toFixed(2)} TB`

    const gb = bytes / 1_000_000_000
    return `${gb.toFixed(2)} GB`
  }

  function getPowerState() {
    if (!drive.isConnected) return 'Disconnected'

    switch (drive.powerState) {
      case 'standby':
        return 'Standby'
      case 'active':
        return 'Active'
      default:
        return 'Unknown'
    }
  }

  function getPowerStateClass() {
    if (!drive.isConnected) return 'inactive'

    switch (drive.powerState) {
      case 'standby':
        return 'standby'
      case 'active':
        return 'active'
      default:
        return 'unknown'
    }
  }

  return (
    <article
      className="dashboard-storage-card panel"
      onClick={openDetails}
    >
      <div className="dashboard-storage-header">
        <h3>{drive.displayName}</h3>

        <span className={drive.isMounted ? 'badge active' : 'badge inactive'}>
          {drive.isMounted ? 'Mounted' : 'Offline'}
        </span>
      </div>

      <div className="dashboard-storage-info">
        <div>
          <span>Power state</span>
          <strong className={`power-state ${getPowerStateClass()}`}>
            {getPowerState()}
          </strong>
        </div>

        <div>
          <span>{t('dashboard.total-space')}</span>
          <strong>{formatBytes(drive.totalBytes)}</strong>
        </div>
      </div>
    </article>
  )
}

export default DashboardStorageCard
