import { apiRequest } from './apiClient'
import { getToken, isTokenValid, invalidateToken } from '../utils/authStorage'

const API_BASE_URL = import.meta.env.VITE_API_BASE_URL

export function getPhotos(page = 1, pageSize = 100, signal) {
    return apiRequest(`/api/photos?page=${page}&pageSize=${pageSize}`, { signal })
}

export function getPhoto(id) {
    return apiRequest(`/api/photos/${encodeURIComponent(id)}`)
}

async function photoRequest(path, signal) {
    const token = getToken()

    if (!isTokenValid(token)) {
        invalidateToken(token)
        throw new Error('Authentication required.')
    }

    const response = await fetch(`${API_BASE_URL}${path}`, {
        method: 'GET',
        headers: {
            Authorization: `Bearer ${token}`
        },
        signal
    })

    if (response.status === 401) {
        invalidateToken(token)
        throw new Error('Session expired. Please log in again.')
    }

    if (!response.ok) {
        throw new Error(`Photo API error (${response.status}).`)
    }

    return response.blob()
}

export function getPhotoThumbnail(id, signal) {
    return photoRequest(`/api/photos/${encodeURIComponent(id)}/thumbnail`, signal)
}

export function getPhotoPreview(id, signal) {
    return photoRequest(`/api/photos/${encodeURIComponent(id)}/preview`, signal)
}

export function getPhotoOriginal(id, signal) {
    return photoRequest(`/api/photos/${encodeURIComponent(id)}/original`, signal)
}

export function downloadPhoto(id, signal) {
    return photoRequest(`/api/photos/${encodeURIComponent(id)}/download`, signal)
}

export function getPhotoFolders(path = '', signal) {
    return apiRequest(`/api/photos/folders?path=${encodeURIComponent(path)}`, { signal })
}

export function getPhotoFolderPosition(path = '', pageSize = 100, signal) {
    return apiRequest(`/api/photos/position?path=${encodeURIComponent(path)}&pageSize=${pageSize}`, { signal })
}