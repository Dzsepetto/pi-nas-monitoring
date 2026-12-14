import { APP_VERSION } from '../utils/appVersion'

const API_BASE_URL = import.meta.env.VITE_API_BASE_URL

export async function getFrontendVersion(signal) {
    if (import.meta.env.DEV) return APP_VERSION

    const response = await fetch(`${import.meta.env.BASE_URL}version.json`, { cache: 'no-store', signal })

    if (!response.ok) {
        throw new Error(`Frontend version check failed (${response.status}).`)
    }

    const version = await response.json()

    if (!version?.version || !version?.buildId) {
        throw new Error('Invalid frontend version response.')
    }

    return version
}

export async function getBackendVersion(signal) {
    const response = await fetch(`${API_BASE_URL}/api/version`, { cache: 'no-store', signal })

    if (!response.ok) {
        throw new Error(`Backend version check failed (${response.status}).`)
    }

    return response.json()
}