
import { useCallback, useEffect, useState } from 'react'
import { useTranslation } from 'react-i18next'
import { getStorageSummary } from '../../../../api/storageApi'
import DashboardStorageCard from '../../../elements/DashboardStorageCard/DashboardStorageCard'
import './DashboardStorageWidget.css'

function DashboardStorageWidget() {
  const { t } = useTranslation()

  const [drives, setDrives] = useState([])
  const [loading, setLoading] = useState(true)
  const [error, setError] = useState(null)

  const loadStorage = useCallback(async (signal) => {
    setLoading(true)
    setError(null)

    try {
      const data = await getStorageSummary()

      if (!signal?.aborted) {
        setDrives(Array.isArray(data) ? data : [])
      }
    } catch (err) {
      if (!signal?.aborted) {
        setError(err.message)
      }
    } finally {
      if (!signal?.aborted) {
        setLoading(false)
      }
    }
  }, [])

  useEffect(() => {
    const controller = new AbortController()

    loadStorage(controller.signal)

    return () => controller.abort()
  }, [loadStorage])

  return (
    <section>
      <div className="widget-header">
        <h2>{t('storage.card-title')}</h2>

        <button
          type="button"
          onClick={() => loadStorage()}
          disabled={loading}
        >
          {loading ? t('storage.refreshing') : t('storage.refresh')}
        </button>
      </div>

      {error && (
        <div className="panel error" role="alert">
          {error}
        </div>
      )}

      {loading && drives.length === 0 && (
        <p>{t('storage.loading')}</p>
      )}

      {!loading && !error && drives.length === 0 && (
        <p>{t('storage.notAvailable')}</p>
      )}

      <div className="dashboard-storage-grid">
        {drives.map((drive) => (
          <DashboardStorageCard key={drive.uuid} drive={drive} />
        ))}
      </div>
    </section>
  )
}

export default DashboardStorageWidget
