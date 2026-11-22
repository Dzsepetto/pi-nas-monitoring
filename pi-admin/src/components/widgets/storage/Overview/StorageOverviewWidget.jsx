
import { useEffect, useState } from 'react'
import { useTranslation } from 'react-i18next'
import { getStorageSummary } from '../../../../api/storageApi'
import StorageOverviewCard from '../../../elements/StorageOverview/StorageOverviewCard'
import './StorageOverviewWidget.css'

function StorageOverviewWidget() {
  const [drives, setDrives] = useState([])
  const [loading, setLoading] = useState(false)
  const [error, setError] = useState(null)
  const { t } = useTranslation()

  async function loadDrives() {
    try {
      setLoading(true)
      setError(null)

      const data = await getStorageSummary()
      setDrives(data ?? [])
    } catch (err) {
      setError(err.message)
    } finally {
      setLoading(false)
    }
  }

  useEffect(() => {
    loadDrives()
  }, [])

  return (
    <section>
      <div className="widget-header">
        <h2>{t('storage.card-title')}</h2>

        <button type="button" onClick={loadDrives} disabled={loading}>
          {loading ? t('storage.refreshing') : t('storage.refresh')}
        </button>
      </div>

      {error && <div className="panel error">{error}</div>}

      {loading && drives.length === 0 && (
        <p>{t('storage.loading')}</p>
      )}

      <div className="storage-overview-grid">
        {drives.map((drive) => (
          <StorageOverviewCard key={drive.uuid} drive={drive} />
        ))}
      </div>
    </section>
  )
}

export default StorageOverviewWidget
