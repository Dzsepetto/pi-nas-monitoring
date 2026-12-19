import { apiRequest } from './apiClient'

export function getPhotoSyncStatus(signal) {
    return apiRequest('/api/photos/sync/status', {
        signal,
        cache: 'no-store'
    })
}

export function startQuickSync() {
    return apiRequest('/api/photos/sync/quick', {
        method: 'POST'
    })
}

export function startFullSync() {
    return apiRequest('/api/photos/sync/full', {
        method: 'POST'
    })
}

export function cancelPhotoSync() {
    return apiRequest('/api/photos/sync/cancel', {
        method: 'POST'
    })
}