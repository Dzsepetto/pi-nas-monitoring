
import { useEffect, useState } from 'react'
import { getStorageSummary } from '../../../../api/storageApi'
import DashboardStorageCard from '../../../elements/DashboardStorageCard/DashboardStorageCard'
import './DashboardStorageWidget.css'

function DashboardStorageWidget() {
  const [drives, setDrives] = useState([])
  const [loading, setLoading] = useState(false)
  const [error, setError] = useState(null)

  async function loadStorage() {
    try {
      setLoading(true)
      setError(null)

      const data = await getStorageSummary()
      setDrives(data)
    } catch (err) {
      setError(err.message)
    } finally {
      setLoading(false)
    }
  }

  useEffect(() => {
    loadStorage()
  }, [])

  return (
    <section>
      <div className="widget-header">
        <h2>Storage</h2>

        <button onClick={loadStorage} disabled={loading}>
          {loading ? 'Refreshing...' : 'Refresh'}
        </button>
      </div>

      {error && <div className="panel error">{error}</div>}

      <div className="dashboard-storage-grid">
        {drives.map((drive) => (
          <DashboardStorageCard key={drive.uuid} drive={drive} />
        ))}
      </div>
    </section>
  )
}

export default DashboardStorageWidget
