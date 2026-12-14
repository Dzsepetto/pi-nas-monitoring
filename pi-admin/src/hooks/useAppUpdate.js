import { useContext } from 'react'
import { UpdateContext } from '../contexts/UpdateContext'

export function useAppUpdate() {
    const context = useContext(UpdateContext)

    if (!context) {
        throw new Error('useAppUpdate must be used within UpdateProvider.')
    }

    return context
}