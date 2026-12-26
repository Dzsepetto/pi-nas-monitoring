
import { useEffect, useState } from 'react'
import { useParams } from 'react-router-dom'
import { useTranslation } from 'react-i18next'
import { getStorageByUuid, refreshStorageDiagnostics } from '../../../../api/storageApi'
import StoragePowerWidget from '../Power/StoragePowerWidget'
import './StorageDetailWidget.css'

function StorageDetailWidget() {
  const { uuid } = useParams()
  const { t, i18n } = useTranslation()

  const [drive, setDrive] = useState(null)
  const [loading, setLoading] = useState(true)
  const [refreshing, setRefreshing] = useState(false)
  const [error, setError] = useState(null)
  const [diagnosticsError, setDiagnosticsError] = useState(null)
  const [showConfirmation, setShowConfirmation] = useState(false)

  useEffect(() => {
    let active = true

    async function load() {
      setLoading(true)
      setDrive(null)
      setError(null)
      setDiagnosticsError(null)
      setShowConfirmation(false)

      try {
        const data = await getStorageByUuid(uuid)

        if (active) setDrive(data)
      } catch (err) {
        if (active) setError(err.message)
      } finally {
        if (active) setLoading(false)
      }
    }

    load()

    return () => {
      active = false
    }
  }, [uuid])

  async function loadDrive() {
    try {
      setLoading(true)
      setError(null)

      const data = await getStorageByUuid(uuid)
      setDrive(data)
    } catch (err) {
      setError(err.message)
    } finally {
      setLoading(false)
    }
  }

  async function handleDiagnosticsRefresh() {
    setShowConfirmation(false)
    setRefreshing(true)
    setDiagnosticsError(null)

    try {
      await refreshStorageDiagnostics(true)

      const data = await getStorageByUuid(uuid)
      setDrive(data)

      if (data?.diagnosticsLastError) {
        setDiagnosticsError(data.diagnosticsLastError)
      }
    } catch (err) {
      setDiagnosticsError(err.message)
    } finally {
      setRefreshing(false)
    }
  }

  function formatDate(value) {
    if (!value) return '–'

    const date = new Date(value)

    return Number.isNaN(date.getTime())
      ? '–'
      : date.toLocaleString(i18n.resolvedLanguage || i18n.language)
  }

  function formatPercent(value) {
    return typeof value === 'number'
      ? `${value.toFixed(2)}%`
      : '–'
  }

  function formatNumber(value, suffix = '') {
    return value !== null && value !== undefined
      ? `${value}${suffix}`
      : '–'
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

  if (loading && !drive) {
    return <section className="panel">{t('storage.loading')}</section>
  }

  if (error && !drive) {
    return <section className="panel error">{error}</section>
  }

  if (!drive) {
    return <section className="panel">{t('storage.noData')}</section>
  }

  // Only /dev/sd* candidates have power-management support in this NAS setup.
  // The actual authorization and physical disk checks are performed by the API/helper.
  const powerCandidate = drive.isConnected &&
    /^\/dev\/sd[a-z]+$/.test(drive.device ?? '') &&
    drive.uuid?.toLowerCase() === uuid.toLowerCase()

  const hasDiagnostics = Boolean(drive.diagnosticsLastUpdated)
  const diagnosticsFresh = hasDiagnostics && drive.diagnosticsIsFresh

  return (
    <section className="panel storage-detail-widget">
      <div className="widget-header">
        <h2>{drive.displayName}</h2>

        <button type="button" onClick={loadDrive} disabled={loading || refreshing}>
          {loading ? t('storage.refreshing') : t('storage.refresh')}
        </button>
      </div>

      {error && (
        <p className="storage-detail-error" role="alert">
          {error}
        </p>
      )}

      <div className="storage-detail-grid">
        <div>
          <span>{t('storage.mountStatus')}</span>
          <strong>
            {!drive.isConnected
              ? t('storage.notConnected')
              : drive.isMounted
                ? t('storage.active')
                : t('storage.notMounted')}
          </strong>
        </div>

        {!powerCandidate && (
          <div>
            <span>{t('storage.powerState')}</span>
            <strong>{getPowerState()}</strong>
          </div>
        )}

        <div>
          <span>{t('storage.device')}</span>
          <strong>{drive.device || '–'}</strong>
        </div>

        <div>
          <span>{t('storage.mountPoint')}</span>
          <strong>{drive.mountPoint || '–'}</strong>
        </div>

        <div>
          <span>{t('storage.used')}</span>
          <strong>{drive.usedText || '–'}</strong>
        </div>

        <div>
          <span>{t('storage.free')}</span>
          <strong>{drive.freeText || '–'}</strong>
        </div>

        <div>
          <span>{t('storage.total')}</span>
          <strong>{drive.totalText || '–'}</strong>
        </div>

        <div>
          <span>{t('storage.usage')}</span>
          <strong>{formatPercent(drive.usedPercent)}</strong>
        </div>
      </div>

      {powerCandidate && (
        <StoragePowerWidget
          key={uuid}
          uuid={uuid}
          diagnosticsBusy={refreshing}
        />
      )}

      <div className="storage-diagnostics-header">
        <div>
          <h3>{t('storageDetail.diagnosticsTitle')}</h3>
          <p>
            {t('storageDetail.lastUpdated')}: {formatDate(drive.diagnosticsLastUpdated)}
          </p>
        </div>

        <span className={`storage-diagnostics-status ${diagnosticsFresh ? 'fresh' : 'stale'}`}>
          {!hasDiagnostics
            ? t('storageDetail.noDiagnostics')
            : diagnosticsFresh
              ? t('storageDetail.fresh')
              : t('storageDetail.stale')}
        </span>
      </div>

      {drive.diagnosticsLastError && (
        <p className="storage-detail-error" role="alert">
          {t('storageDetail.lastError')}: {drive.diagnosticsLastError}
        </p>
      )}

      {diagnosticsError && (
        <p className="storage-detail-error" role="alert">
          {diagnosticsError}
        </p>
      )}

      {!hasDiagnostics && (
        <p className="storage-diagnostics-notice">
          {t('storageDetail.noDiagnosticsMessage')}
        </p>
      )}

      {hasDiagnostics && !diagnosticsFresh && (
        <p className="storage-diagnostics-notice">
          {t('storageDetail.staleDiagnosticsMessage')}
        </p>
      )}

      <div className="storage-detail-grid">
        <div>
          <span>{t('storage.health')}</span>
          <strong>{formatNumber(drive.healthPercent, '%')}</strong>
        </div>

        <div>
          <span>{t('storage.temperature')}</span>
          <strong>{formatNumber(drive.temperatureC, ' °C')}</strong>
        </div>

        <div>
          <span>{t('storage.powerOnHours')}</span>
          <strong>{formatNumber(drive.powerOnHours, ` ${t('storage.hours')}`)}</strong>
        </div>

        <div>
          <span>{t('storage.model')}</span>
          <strong>{drive.model || '–'}</strong>
        </div>

        <div>
          <span>{t('storage.serialNumber')}</span>
          <strong>{drive.serialNumber || '–'}</strong>
        </div>

        <div>
          <span>{t('storage.interface')}</span>
          <strong>{drive.interface || '–'}</strong>
        </div>
      </div>

      <div className="storage-diagnostics-actions">
        <button
          type="button"
          onClick={() => setShowConfirmation(true)}
          disabled={refreshing || loading}
        >
          {refreshing
            ? t('storageDetail.refreshingDiagnostics')
            : t('storageDetail.refreshDiagnostics')}
        </button>

        <p>{t('storageDetail.wakeWarning')}</p>
      </div>

      {showConfirmation && (
        <div className="storage-confirm-overlay">
          <div
            className="storage-confirm-dialog"
            role="alertdialog"
            aria-modal="true"
            aria-labelledby="storage-confirm-title"
            aria-describedby="storage-confirm-description"
          >
            <h3 id="storage-confirm-title">
              {t('storageDetail.confirmTitle')}
            </h3>

            <p id="storage-confirm-description">
              {t('storageDetail.confirmDescription')}
            </p>

            <p>{t('storageDetail.confirmQuestion')}</p>

            <div className="storage-confirm-actions">
              <button type="button" onClick={() => setShowConfirmation(false)}>
                {t('storageDetail.cancel')}
              </button>

              <button type="button" onClick={handleDiagnosticsRefresh}>
                {t('storageDetail.startScan')}
              </button>
            </div>
          </div>
        </div>
      )}
    </section>
  )
}

export default StorageDetailWidget
