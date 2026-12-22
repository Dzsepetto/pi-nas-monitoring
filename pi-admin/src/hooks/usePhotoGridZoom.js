import {
    useState,
    useEffect,
    useLayoutEffect,
    useRef,
    useCallback
} from 'react'
import { getPhotoGridGap } from '../utils/photoGridLayout'

export const MIN_COLUMNS = 2
export const MAX_COLUMNS = 20
const STORAGE_KEY = 'pi-photos-grid-columns'

const ANIMATION_DURATION = 260
const ZOOM_IN_THRESHOLD = 1.32
const ZOOM_OUT_THRESHOLD = 0.76

function clamp(value, min, max) {
    return Math.max(min, Math.min(max, value))
}

function getDefaultColumns() {
    const saved = Number(localStorage.getItem(STORAGE_KEY))

    if (
        Number.isInteger(saved) &&
        saved >= MIN_COLUMNS &&
        saved <= MAX_COLUMNS
    ) {
        return saved
    }

    if (window.innerWidth <= 600) return 3
    if (window.innerWidth <= 1024) return 4
    return 6
}

function getGesture(touches) {
    const first = touches[0]
    const second = touches[1]

    return {
        distance: Math.max(1, Math.hypot(
            first.clientX - second.clientX,
            first.clientY - second.clientY
        )),
        x: (first.clientX + second.clientX) / 2,
        y: (first.clientY + second.clientY) / 2
    }
}

function prefersReducedMotion() {
    return window.matchMedia('(prefers-reduced-motion: reduce)').matches
}

function getHeaderBottom() {
    return Math.max(0,
        document.querySelector('.photos-header')?.getBoundingClientRect().bottom || 0
    )
}

function getTiles(container, visibleOnly = false) {
    const top = visibleOnly ? getHeaderBottom() : -Infinity
    const bottom = visibleOnly ? window.innerHeight : Infinity
    const tiles = []

    for (const element of container.querySelectorAll('[data-photo-id]')) {
        const rect = element.getBoundingClientRect()

        if (rect.width && rect.height && rect.bottom > top && rect.top < bottom) {
            tiles.push({ element, rect })
        }
    }

    return tiles
}

function findAnchor(container, x, y) {
    const direct = document.elementFromPoint(x, y)?.closest('[data-photo-id]')
    let element = direct && container.contains(direct) ? direct : null

    if (!element) {
        let closestDistance = Infinity

        for (const tile of getTiles(container, true)) {
            const { rect } = tile
            const dx = rect.left + rect.width / 2 - x
            const dy = rect.top + rect.height / 2 - y
            const distance = dx * dx + dy * dy

            if (distance < closestDistance) {
                closestDistance = distance
                element = tile.element
            }
        }
    }

    if (!element) return null

    const rect = element.getBoundingClientRect()
    const ratioY = clamp((y - rect.top) / Math.max(rect.height, 1), 0, 1)

    return {
        id: element.dataset.photoId,
        element,
        ratioY,
        viewportY: rect.top + rect.height * ratioY
    }
}

// Snapshot only the visible photos. The canvas keeps its own pixels even
// when a virtual thumbnail is unmounted and its Blob URL is revoked.
function createOverlay(container, previousOverlay = null) {
    if (prefersReducedMotion()) return null

    const width = window.innerWidth
    const height = window.innerHeight
    const dpr = Math.min(window.devicePixelRatio || 1, 2)
    const canvas = document.createElement('canvas')

    canvas.width = Math.max(1, Math.round(width * dpr))
    canvas.height = Math.max(1, Math.round(height * dpr))
    const overlay = document.createElement('div')
    overlay.className = 'photo-zoom-overlay'
    overlay.setAttribute('aria-hidden', 'true')
    overlay.inert = true
    overlay.style.clipPath = `inset(${getHeaderBottom()}px 0 0 0)`

    canvas.style.position = 'absolute'
    canvas.style.top = '0'
    canvas.style.left = '0'
    canvas.style.width = `${width}px`
    canvas.style.height = `${height}px`
    canvas.style.transformOrigin = '0 0'

    overlay.appendChild(canvas)

    const ctx = canvas.getContext('2d')

    if (!ctx) return null

    ctx.scale(dpr, dpr)
    ctx.beginPath()
    ctx.rect(0, getHeaderBottom(), width, Math.max(0, height - getHeaderBottom()))
    ctx.clip()

    const background = getComputedStyle(container)
        .getPropertyValue('--photos-surface').trim() || '#f5f5f7'

    for (const { element, rect } of getTiles(container, true)) {
        ctx.fillStyle = background
        ctx.fillRect(rect.left, rect.top, rect.width, rect.height)

        const img = element.querySelector('img')

        if (img?.complete && img.naturalWidth && img.naturalHeight) {
            const imageRect = img.getBoundingClientRect()

            if (imageRect.width && imageRect.height) {
                const cover = Math.max(
                    imageRect.width / img.naturalWidth,
                    imageRect.height / img.naturalHeight
                )

                const sourceWidth = imageRect.width / cover
                const sourceHeight = imageRect.height / cover

                ctx.save()
                ctx.beginPath()
                ctx.rect(rect.left, rect.top, rect.width, rect.height)
                ctx.clip()

                try {
                    ctx.drawImage(
                        img,
                        (img.naturalWidth - sourceWidth) / 2,
                        (img.naturalHeight - sourceHeight) / 2,
                        sourceWidth,
                        sourceHeight,
                        imageRect.left,
                        imageRect.top,
                        imageRect.width,
                        imageRect.height
                    )
                } catch {
                    // The placeholder is still available during the fade.
                }

                ctx.restore()
            }
        }

        const selection = element.querySelector('.photo-selection-indicator')

        if (selection) {
            const r = selection.getBoundingClientRect()
            const style = getComputedStyle(selection)
            const radius = Math.min(r.width, r.height) / 2

            if (radius > 0) {
                ctx.beginPath()
                ctx.arc(r.left + r.width / 2, r.top + r.height / 2, radius, 0, Math.PI * 2)
                ctx.fillStyle = style.backgroundColor
                ctx.fill()
                ctx.strokeStyle = '#fff'
                ctx.lineWidth = Math.min(2, radius / 3)
                ctx.stroke()

                if (selection.textContent.trim()) {
                    ctx.fillStyle = '#fff'
                    ctx.font = `600 ${Math.max(8, radius)}px sans-serif`
                    ctx.textAlign = 'center'
                    ctx.textBaseline = 'middle'
                    ctx.fillText('✓', r.left + r.width / 2, r.top + r.height / 2)
                }
            }
        }
    }

    // If a second threshold is crossed before the first fade finishes,
    // preserve the actual blended image rather than abruptly removing it.
    const previousCanvas = previousOverlay?.querySelector('canvas')

    if (
        previousOverlay?.isConnected &&
        previousCanvas?.width &&
        previousCanvas?.height
    ) {
        const opacity = Number(getComputedStyle(previousOverlay).opacity)
        const rect = previousCanvas.getBoundingClientRect()

        if (opacity > 0 && rect.width && rect.height) {
            ctx.save()
            ctx.globalAlpha = opacity

            try {
                ctx.drawImage(previousCanvas, rect.left, rect.top, rect.width, rect.height)
            } catch {
                // The live grid snapshot remains available.
            }

            ctx.restore()
        }
    }

    document.body.appendChild(overlay)
    return overlay
}

function discardOverlay(overlay) {
    if (!overlay) return

    const canvas = overlay.querySelector('canvas')

    overlay.remove()

    if (canvas) {
        // Release the backing bitmap immediately.
        canvas.width = 0
        canvas.height = 0
    }
}

function resetTiles(tiles, animate = false) {
    const animations = []
    const shouldAnimate = animate && !prefersReducedMotion()

    for (const { element, rect } of tiles) {
        const previousTransform = element.style.transform
        element.style.removeProperty('transform')

        if (
            shouldAnimate &&
            previousTransform &&
            element.isConnected &&
            rect.bottom > 0 &&
            rect.top < window.innerHeight
        ) {
            const animation = element.animate(
                [{ transform: previousTransform }, { transform: 'none' }],
                { duration: 140, easing: 'ease-out' }
            )
            animations.push(animation)
        }
    }

    return animations
}

export default function usePhotoGridZoom(enabled = true, virtualGridRef = null) {
    const [columns, setColumnsState] = useState(getDefaultColumns)
    const [isZooming, setIsZooming] = useState(false)

    const containerRef = useRef(null)
    const columnsRef = useRef(columns)
    const gestureRef = useRef(null)
    const pendingRef = useRef(null)

    const overlayRef = useRef(null)
    const animationsRef = useRef([])
    const resumeFrameRef = useRef(null)

    const lastWheelRef = useRef(0)
    const suppressClickUntilRef = useRef(0)

    const clearTransition = useCallback(() => {
        discardOverlay(overlayRef.current)
        overlayRef.current = null

        for (const animation of animationsRef.current) {
            animation.cancel()
        }

        animationsRef.current = []
    }, [])

    const beginGesture = useCallback((point) => {
        const container = containerRef.current
        if (!container) return

        virtualGridRef?.current?.setViewportLocked(true)

        const tiles = getTiles(container)
        const currentColumns = columnsRef.current
        const gridWidth = container.querySelector('.virtual-photo-grid')
            ?.getBoundingClientRect().width
        const mobile = window.innerWidth <= 768
        const tileWidth = tiles[0]?.rect.width

        const getTargetScale = (targetColumns) => {
            if (!gridWidth || !tileWidth || targetColumns < MIN_COLUMNS || targetColumns > MAX_COLUMNS) {
                return currentColumns / Math.max(1, targetColumns)
            }

            const targetGap = getPhotoGridGap(targetColumns, mobile)

            const targetWidth =
                (gridWidth - targetGap * (targetColumns - 1)) / targetColumns
                
            return Math.max(1, targetWidth) / tileWidth
        }

        gestureRef.current = {
            columns: currentColumns,
            zoomInScale: getTargetScale(currentColumns - 1),
            zoomOutScale: getTargetScale(currentColumns + 1),
            distance: point.distance,
            startX: point.x,
            startY: point.y,
            // Capture every mounted tile, including the virtual overscan.
            tiles,
            anchor: findAnchor(container, point.x, point.y)
        }

        setIsZooming(true)
    }, [virtualGridRef])

    const previewGesture = useCallback((point) => {
        const gesture = gestureRef.current
        if (!gesture) return

        const rawScale = point.distance / gesture.distance
        let scale = 1

        if (rawScale > 1 && gesture.columns > MIN_COLUMNS) {
            const progress = clamp((rawScale - 1) / (ZOOM_IN_THRESHOLD - 1), 0, 1)
            const targetScale = gesture.zoomInScale
            scale = 1 + (targetScale - 1) * progress
        } else if (rawScale < 1 && gesture.columns < MAX_COLUMNS) {
            const progress = clamp((1 - rawScale) / (1 - ZOOM_OUT_THRESHOLD), 0, 1)
            const targetScale = gesture.zoomOutScale
            scale = 1 + (targetScale - 1) * progress
        }

        // No DOM reads here: the geometry was measured once per zoom step.
        for (const { element, rect } of gesture.tiles) {
            if (!element.isConnected) continue

            const centerX = rect.left + rect.width / 2
            const centerY = rect.top + rect.height / 2
            const dx = point.x + (centerX - gesture.startX) * scale - centerX
            const dy = point.y + (centerY - gesture.startY) * scale - centerY

            element.style.transform = `translate3d(${dx}px, ${dy}px, 0) scale(${scale})`
        }

        // During the fade the previous scene must follow the same gesture
        // as the live grid; only its opacity is animated independently.
        const canvas = overlayRef.current?.firstElementChild

        if (canvas) {
            const dx = point.x - gesture.startX * scale
            const dy = point.y - gesture.startY * scale

            canvas.style.transform = `translate3d(${dx}px, ${dy}px, 0) scale(${scale})`
        }
    }, [])

    const commitColumns = useCallback((value, x, y, resumePoint = null) => {
        const container = containerRef.current
        const next = clamp(Math.round(value), MIN_COLUMNS, MAX_COLUMNS)

        if (!container || pendingRef.current || next === columnsRef.current) return

        const gesture = gestureRef.current
        let anchor = gesture?.anchor ?? findAnchor(container, x, y)

        if (anchor?.element?.isConnected) {
            const rect = anchor.element.getBoundingClientRect()
            anchor = { ...anchor, viewportY: rect.top + rect.height * anchor.ratioY }
        }

        const overlay = createOverlay(container, overlayRef.current)

        // The previous blend is captured before stopping its animation.
        clearTransition()
        overlayRef.current = overlay

        if (gesture) resetTiles(gesture.tiles)

        gestureRef.current = null
        pendingRef.current = {
            anchor,
            resumePoint,
            latestPoint: resumePoint,
            overlay,
            committed: false
        }

        // Keep busy while the destination layout is being committed.
        setIsZooming(true)
        virtualGridRef?.current?.setViewportLocked(true)
        columnsRef.current = next
        setColumnsState(next)
    }, [clearTransition, virtualGridRef])

    const setColumns = useCallback((value) => {
        if (!enabled || gestureRef.current || pendingRef.current) return

        const next = typeof value === 'function'
            ? value(columnsRef.current)
            : value

        commitColumns(next, window.innerWidth / 2, window.innerHeight / 2)
    }, [commitColumns, enabled])

    useLayoutEffect(() => {
        columnsRef.current = columns

        const pending = pendingRef.current
        const container = containerRef.current

        if (!pending || !container || pending.committed) return

        pending.committed = true

        if (pending.anchor) {
            const anchor = pending.anchor
            const rect = virtualGridRef?.current?.getPhotoRect(anchor.id) ??
                (anchor.element?.isConnected ? anchor.element.getBoundingClientRect() : null)

            if (rect) {
                const newY = rect.top + rect.height * anchor.ratioY
                window.scrollBy({ top: newY - anchor.viewportY, left: 0, behavior: 'instant' })
            }
        }

        // Refresh synchronously from the new layout; the child schedules
        // its virtual-row render before the next animation frame.
        virtualGridRef?.current?.refresh(true)

        resumeFrameRef.current = requestAnimationFrame(() => {
            resumeFrameRef.current = null

            if (pendingRef.current !== pending) return

            pendingRef.current = null

            const overlay = pending.overlay

            if (overlay && overlay.isConnected && !prefersReducedMotion()) {
                // A single outgoing layer over the opaque destination
                // already produces a crossfade; no per-tile fades needed.
                const animation = overlay.animate(
                    [{ opacity: 1 }, { opacity: 0 }],
                    { duration: ANIMATION_DURATION, easing: 'ease-out', fill: 'forwards' }
                )

                animationsRef.current.push(animation)

                const remove = () => {
                    discardOverlay(overlay)

                    if (overlayRef.current === overlay) {
                        overlayRef.current = null
                    }
                }

                animation.finished.then(remove, remove)
            } else if (overlay) {
                discardOverlay(overlay)
                if (overlayRef.current === overlay) overlayRef.current = null
            }

            // Re-measure only after the destination virtual rows are rendered.
            if (pending.resumePoint) {
                beginGesture(pending.resumePoint)

                // Do not lose finger travel while React commits the grid.
                if (pending.latestPoint) {
                    previewGesture(pending.latestPoint)
                }
            } else {
                virtualGridRef?.current?.setViewportLocked(false)
                setIsZooming(false)
            }
        })
    }, [columns, beginGesture, previewGesture, virtualGridRef])

    useEffect(() => {
        localStorage.setItem(STORAGE_KEY, String(columns))
    }, [columns])

    useEffect(() => {
        const container = containerRef.current
        if (!container || !enabled) return

        let moveFrame = null
        let latestPoint = null
        const touchTargets = new Set()
        const handledEvents = new WeakSet()

        function cancelMove() {
            if (moveFrame !== null) {
                cancelAnimationFrame(moveFrame)
                moveFrame = null
            }

            latestPoint = null
        }

        function detachTargets() {
            for (const target of touchTargets) {
                target.removeEventListener('touchmove', handleTouchMove)
                target.removeEventListener('touchend', handleTouchEnd)
                target.removeEventListener('touchcancel', handleTouchCancel)
            }

            touchTargets.clear()
        }

        function handleTouchStart(event) {
            if (event.touches.length !== 2) return
            if (gestureRef.current || pendingRef.current) return
            if (!event.target.closest?.('.photo-grid')) return

            if (event.cancelable) event.preventDefault()

            clearTransition()
            beginGesture(getGesture(event.touches))

            // Touch events can still target a node removed by virtualization.
            // Keep direct listeners on the original touch targets as well.
            for (const touch of Array.from(event.touches)) {
                const target = touch.target

                if (!target?.addEventListener || touchTargets.has(target)) continue

                touchTargets.add(target)
                target.addEventListener('touchmove', handleTouchMove, { passive: false })
                target.addEventListener('touchend', handleTouchEnd)
                target.addEventListener('touchcancel', handleTouchCancel)
            }
        }

        function processPoint() {
            moveFrame = null
            const point = latestPoint
            latestPoint = null

            if (!point) return

            if (pendingRef.current) {
                if (pendingRef.current.resumePoint) {
                    pendingRef.current.latestPoint = point
                }
                return
            }

            const gesture = gestureRef.current
            if (!gesture) return

            previewGesture(point)

            const rawScale = point.distance / gesture.distance

            if (rawScale >= ZOOM_IN_THRESHOLD && gesture.columns > MIN_COLUMNS) {
                commitColumns(gesture.columns - 1, point.x, point.y, point)
            } else if (rawScale <= ZOOM_OUT_THRESHOLD && gesture.columns < MAX_COLUMNS) {
                commitColumns(gesture.columns + 1, point.x, point.y, point)
            }
        }

        function handleTouchMove(event) {
            if (handledEvents.has(event)) return
            if (event.touches.length !== 2) return

            const pending = pendingRef.current

            if (!gestureRef.current && !pending?.resumePoint) return

            handledEvents.add(event)

            if (event.cancelable) event.preventDefault()

            const point = getGesture(event.touches)

            if (pending) {
                pending.latestPoint = point
                return
            }

            latestPoint = point

            // Coalesce multiple touchmove events into one visual update.
            if (moveFrame === null) {
                moveFrame = requestAnimationFrame(processPoint)
            }
        }

        function finishGesture(cancelled = false) {
            const gesture = gestureRef.current
            const pending = pendingRef.current

            if (!gesture && !pending?.resumePoint) return

            if (moveFrame !== null && !cancelled) {
                cancelAnimationFrame(moveFrame)
                processPoint()
            }

            cancelMove()
            detachTargets()

            if (gestureRef.current) {
                animationsRef.current.push(...resetTiles(gestureRef.current.tiles, !cancelled))

                // Match the outgoing fade layer to the live grid's settle.
                const canvas = overlayRef.current?.firstElementChild

                if (canvas?.style.transform) {
                    const previousTransform = canvas.style.transform
                    canvas.style.removeProperty('transform')

                    if (!cancelled && !prefersReducedMotion()) {
                        animationsRef.current.push(canvas.animate(
                            [{ transform: previousTransform }, { transform: 'none' }],
                            { duration: 140, easing: 'ease-out' }
                        ))
                    }
                }

                gestureRef.current = null
            }

            suppressClickUntilRef.current = Date.now() + 350

            if (pendingRef.current) {
                pendingRef.current.resumePoint = null
            } else {
                virtualGridRef?.current?.setViewportLocked(false)
                setIsZooming(false)
            }
        }

        function handleTouchEnd(event) {
            if (event.touches.length < 2) finishGesture()
        }

        function handleTouchCancel() {
            finishGesture(true)
        }

        function handleWheel(event) {
            if (!event.ctrlKey) return

            event.preventDefault()

            if (gestureRef.current || pendingRef.current) return

            const now = Date.now()
            if (now - lastWheelRef.current < 180) return
            lastWheelRef.current = now

            commitColumns(
                columnsRef.current + (event.deltaY > 0 ? 1 : -1),
                event.clientX,
                event.clientY
            )
        }

        function preventNativeGesture(event) {
            if (event.cancelable) event.preventDefault()
        }

        function handleClick(event) {
            if (gestureRef.current || pendingRef.current || Date.now() < suppressClickUntilRef.current) {
                event.preventDefault()
                event.stopPropagation()
            }
        }

        container.addEventListener('touchstart', handleTouchStart, { passive: false })
        window.addEventListener('touchmove', handleTouchMove, { passive: false, capture: true })
        window.addEventListener('touchend', handleTouchEnd, true)
        window.addEventListener('touchcancel', handleTouchCancel, true)

        container.addEventListener('wheel', handleWheel, { passive: false })
        container.addEventListener('gesturestart', preventNativeGesture, { passive: false })
        container.addEventListener('gesturechange', preventNativeGesture, { passive: false })
        container.addEventListener('gestureend', preventNativeGesture, { passive: false })
        container.addEventListener('click', handleClick, true)

        return () => {
            container.removeEventListener('touchstart', handleTouchStart)
            window.removeEventListener('touchmove', handleTouchMove, true)
            window.removeEventListener('touchend', handleTouchEnd, true)
            window.removeEventListener('touchcancel', handleTouchCancel, true)

            container.removeEventListener('wheel', handleWheel)
            container.removeEventListener('gesturestart', preventNativeGesture)
            container.removeEventListener('gesturechange', preventNativeGesture)
            container.removeEventListener('gestureend', preventNativeGesture)
            container.removeEventListener('click', handleClick, true)

            cancelMove()
            detachTargets()

            if (resumeFrameRef.current !== null) {
                cancelAnimationFrame(resumeFrameRef.current)
                resumeFrameRef.current = null
            }

            if (gestureRef.current) resetTiles(gestureRef.current.tiles)

            gestureRef.current = null
            pendingRef.current = null

            clearTransition()
            virtualGridRef?.current?.setViewportLocked(false)
            setIsZooming(false)
        }
    }, [enabled, beginGesture, previewGesture, commitColumns, clearTransition, virtualGridRef])

    const isGestureActive = useCallback(
        () => Boolean(gestureRef.current || pendingRef.current),
        []
    )

    return { containerRef, columns, setColumns, isZooming, isGestureActive }
}
