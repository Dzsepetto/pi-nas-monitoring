
const TOKEN_KEY = 'token'

export const AUTH_CHANGED_EVENT = 'auth-changed'

export function getToken() {
    return localStorage.getItem(TOKEN_KEY)
}

export function saveToken(token) {
    localStorage.setItem(TOKEN_KEY, token)
    window.dispatchEvent(new Event(AUTH_CHANGED_EVENT))
}

export function removeToken() {
    localStorage.removeItem(TOKEN_KEY)
    window.dispatchEvent(new Event(AUTH_CHANGED_EVENT))
}

export function getTokenExpiration(token) {
    if (!token) return 0

    try {
        const parts = token.split('.')

        if (parts.length !== 3) return 0

        const base64 = parts[1].replace(/-/g, '+').replace(/_/g, '/')
        const payload = JSON.parse(atob(base64))

        return Number.isFinite(payload.exp) ? payload.exp * 1000 : 0
    } catch {
        return 0
    }
}

export function isTokenValid(token) {
    return getTokenExpiration(token) > Date.now()
}

export function invalidateToken(expectedToken) {
    if (getToken() === expectedToken) {
        removeToken()
    }
}
