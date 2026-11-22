import { apiRequest } from './apiClient'

export async function getStorageSummary() {
  return apiRequest('/api/storage/summary')
}
