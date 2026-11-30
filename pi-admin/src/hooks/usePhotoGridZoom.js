import { useState, useEffect, useRef } from 'react'

const MIN_COLUMNS = 2
const MAX_COLUMNS = 8
const STORAGE_KEY = 'pi-photos-grid-columns'

function getDefaultColumns() {
    const saved = Number(localStorage.getItem(STORAGE_KEY))

    if (saved >= MIN_COLUMNS && saved <= MAX_COLUMNS) {
        return saved
    }

    if (window.innerWidth <= 600) return 3
    if (window.innerWidth <= 1024) return 4

    return 6
}

function getDistance(touches) {
    const dx = touches[0].clientX - touches[1].clientX
    const dy = touches[0].clientY - touches[1].clientY

    return Math.hypot(dx, dy)
}

export default function usePhotoGridZoom() {
    const [columns, setColumns] = useState(getDefaultColumns)

    const containerRef = useRef(null)
    const columnsRef = useRef(columns)
    const pinchDistanceRef = useRef(null)
    const anchorRef = useRef(null)
    const lastWheelRef = useRef(0)

    useEffect(() => {
        columnsRef.current = columns
        localStorage.setItem(STORAGE_KEY, String(columns))

        const anchor = anchorRef.current

        if (anchor?.element?.isConnected) {
            const newTop = anchor.element.getBoundingClientRect().top

            window.scrollBy(0, newTop - anchor.top)
        }

        anchorRef.current = null
    }, [columns])

    useEffect(() => {
        const container = containerRef.current

        if (!container) return

        const changeColumns = (value, x, y) => {
            const next = Math.max(MIN_COLUMNS, Math.min(MAX_COLUMNS, value))

            if (next === columnsRef.current) return

            const element = document.elementFromPoint(x, y)?.closest('.photo-thumbnail')

            if (element && container.contains(element)) {
                anchorRef.current = {
                    element,
                    top: element.getBoundingClientRect().top
                }
            }

            columnsRef.current = next
            setColumns(next)
        }

        const handleTouchStart = (event) => {
            if (event.touches.length !== 2) return

            pinchDistanceRef.current = getDistance(event.touches)
        }

        const handleTouchMove = (event) => {
            if (event.touches.length !== 2 || pinchDistanceRef.current === null) return

            if (event.cancelable) {
                event.preventDefault()
            }

            const distance = getDistance(event.touches)
            const ratio = distance / pinchDistanceRef.current

            const x = (event.touches[0].clientX + event.touches[1].clientX) / 2
            const y = (event.touches[0].clientY + event.touches[1].clientY) / 2

            if (ratio > 1.25) {
                changeColumns(columnsRef.current - 1, x, y)
                pinchDistanceRef.current = distance
            } else if (ratio < 0.8) {
                changeColumns(columnsRef.current + 1, x, y)
                pinchDistanceRef.current = distance
            }
        }

        const handleTouchEnd = () => {
            pinchDistanceRef.current = null
        }

        const handleWheel = (event) => {
            if (!event.ctrlKey) return

            event.preventDefault()

            const now = Date.now()

            if (now - lastWheelRef.current < 120) return

            lastWheelRef.current = now

            changeColumns(
                columnsRef.current + (event.deltaY > 0 ? 1 : -1),
                event.clientX,
                event.clientY
            )
        }

        const preventGesture = (event) => {
            if (event.cancelable) {
                event.preventDefault()
            }
        }

        container.addEventListener('touchstart', handleTouchStart, { passive: true })
        container.addEventListener('touchmove', handleTouchMove, { passive: false })
        container.addEventListener('touchend', handleTouchEnd)
        container.addEventListener('touchcancel', handleTouchEnd)
        container.addEventListener('wheel', handleWheel, { passive: false })

        container.addEventListener('gesturestart', preventGesture)
        container.addEventListener('gesturechange', preventGesture)

        return () => {
            container.removeEventListener('touchstart', handleTouchStart)
            container.removeEventListener('touchmove', handleTouchMove)
            container.removeEventListener('touchend', handleTouchEnd)
            container.removeEventListener('touchcancel', handleTouchEnd)
            container.removeEventListener('wheel', handleWheel)

            container.removeEventListener('gesturestart', preventGesture)
            container.removeEventListener('gesturechange', preventGesture)
        }
    }, [])

    return {
        containerRef,
        columns,
        setColumns
    }
}