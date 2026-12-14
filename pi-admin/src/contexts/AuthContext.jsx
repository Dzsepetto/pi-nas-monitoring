
import { createContext, useEffect, useState } from 'react'
import { getToken, removeToken, saveToken, isTokenValid, getTokenExpiration, AUTH_CHANGED_EVENT } from '../utils/authStorage'

export const AuthContext = createContext(null)

export function AuthProvider({ children }) {
    const [token, setToken] = useState(() => {
        const storedToken = getToken()

        return isTokenValid(storedToken) ? storedToken : null
    })

    const isAuthenticated = isTokenValid(token)

    function login(token) {
        if (!isTokenValid(token)) {
            throw new Error('Invalid or expired authentication token.')
        }

        saveToken(token)
        setToken(token)
    }

    function logout() {
        removeToken()
        setToken(null)
    }

    useEffect(() => {
        function checkAuthentication() {
            const storedToken = getToken()

            if (!isTokenValid(storedToken)) {
                if (storedToken !== null) {
                    removeToken()
                }

                setToken(null)
                return
            }

            setToken(storedToken)
        }

        window.addEventListener(AUTH_CHANGED_EVENT, checkAuthentication)
        window.addEventListener('storage', checkAuthentication)
        window.addEventListener('focus', checkAuthentication)
        window.addEventListener('pageshow', checkAuthentication)
        document.addEventListener('visibilitychange', checkAuthentication)

        checkAuthentication()

        return () => {
            window.removeEventListener(AUTH_CHANGED_EVENT, checkAuthentication)
            window.removeEventListener('storage', checkAuthentication)
            window.removeEventListener('focus', checkAuthentication)
            window.removeEventListener('pageshow', checkAuthentication)
            document.removeEventListener('visibilitychange', checkAuthentication)
        }
    }, [])

    useEffect(() => {
        if (!token) return

        let timeout

        function scheduleExpiration() {
            const remaining = getTokenExpiration(token) - Date.now()

            if (remaining <= 0) {
                if (getToken() === token) {
                    removeToken()
                }

                return
            }

            timeout = setTimeout(scheduleExpiration, Math.min(remaining, 2147483647))
        }

        scheduleExpiration()

        return () => clearTimeout(timeout)
    }, [token])

    return (
        <AuthContext.Provider
            value={{
                token,
                isAuthenticated,
                isLoading: false,
                login,
                logout
            }}
        >
            {children}
        </AuthContext.Provider>
    )
}
