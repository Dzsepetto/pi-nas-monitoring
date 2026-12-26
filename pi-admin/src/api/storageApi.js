
import { apiRequest } from './apiClient'

export function getStorageSummary() {
  return apiRequest('/api/storage/summary')
}

export function getStorageDetails() {
  return apiRequest('/api/storage')
}

export function getStorageByUuid(uuid) {
  return apiRequest(`/api/storage/${encodeURIComponent(uuid)}`)
}

export function getStorageDiagnostics() {
  return apiRequest('/api/storage/diagnostics')
}

export function refreshStorageDiagnostics(force = false) {
  const query = force ? '?force=true' : ''

  return apiRequest(`/api/storage/diagnostics/refresh${query}`, {
    method: 'POST'
  })
}

export function getStoragePower(uuid, signal) {
  return apiRequest(`/api/storage/${encodeURIComponent(uuid)}/power`, {
    signal,
    cache: 'no-store'
  })
}

export function updateStoragePower(uuid, idleTimeoutSeconds) {
  return apiRequest(`/api/storage/${encodeURIComponent(uuid)}/power`, {
    method: 'PUT',
    body: JSON.stringify({ idleTimeoutSeconds })
  })
}
