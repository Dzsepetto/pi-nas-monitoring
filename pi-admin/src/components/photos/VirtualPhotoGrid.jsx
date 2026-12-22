import {
    forwardRef,
    useState,
    useRef,
    useMemo,
    useCallback,
    useLayoutEffect,
    useImperativeHandle
} from 'react'

import PhotoThumbnail from './PhotoThumbnail'
import { getPhotoGridGap } from '../../utils/photoGridLayout'

const OVERSCAN = 800

function getHeaderBottom() {
    return Math.max(
        0,
        document.querySelector('.photos-header')
            ?.getBoundingClientRect().bottom || 0
    )
}

function buildLayout(groups, width, columns, mobile) {
    const padding = mobile ? 0 : 24
    const gap = getPhotoGridGap(columns, mobile)

    const headingHeight = mobile ? 40 : 48
    const groupMargin = mobile ? 4 : 8

    const gridWidth = Math.max(0, width - padding * 2)

    const tileSize = Math.max(
        1,
        (gridWidth - gap * (columns - 1)) / columns
    )

    const rowPitch = tileSize + gap

    const layouts = []
    const photoPositions = new Map()

    let top = 0

    for (const group of groups) {
        const rowCount = Math.ceil(
            group.photos.length / columns
        )

        const gridHeight = rowCount > 0
            ? rowCount * rowPitch - gap
            : 0

        const height = headingHeight + gridHeight

        const groupLayout = {
            ...group,
            top,
            height,
            bottom: top + height,
            gridTop: top + headingHeight,
            gridHeight,
            rowCount
        }

        layouts.push(groupLayout)

        group.photos.forEach((photo, index) => {
            const row = Math.floor(index / columns)
            const column = index % columns

            photoPositions.set(photo.id, {
                top: groupLayout.gridTop + row * rowPitch,
                left: padding + column * rowPitch
            })
        })

        top += height + groupMargin
    }

    return {
        groups: layouts,
        photoPositions,
        height: top,
        padding,
        gap,
        gridWidth,
        tileSize,
        rowPitch,
        headingHeight
    }
}

function findFirstGroup(groups, position) {
    let low = 0
    let high = groups.length

    while (low < high) {
        const mid = Math.floor((low + high) / 2)

        if (groups[mid].bottom <= position) {
            low = mid + 1
        } else {
            high = mid
        }
    }

    return low
}

const VirtualPhotoGrid = forwardRef(function VirtualPhotoGrid(
    {
        groups,
        columns,
        selectedIds,
        selectionMode,
        onPhotoClick,
        onLayoutReady
    },
    ref
) {
    const rootRef = useRef(null)
    const viewportLockedRef = useRef(false)

    const [metrics, setMetrics] = useState({
        width: 0,
        mobile: window.innerWidth <= 768
    })

    const [viewport, setViewport] = useState({
        top: 0,
        bottom: window.innerHeight
    })

    const refresh = useCallback((force = false) => {
        if (viewportLockedRef.current && force !== true) return

        const root = rootRef.current

        if (!root) return

        const rect = root.getBoundingClientRect()

        const top = getHeaderBottom() - rect.top
        const bottom = window.innerHeight - rect.top

        setViewport(previous => {
            if (
                Math.abs(previous.top - top) < 1 &&
                Math.abs(previous.bottom - bottom) < 1
            ) {
                return previous
            }

            return { top, bottom }
        })
    }, [])

    const setViewportLocked = useCallback((locked) => {
        viewportLockedRef.current = locked

        if (!locked) {
            refresh(true)
        }
    }, [refresh])

    useLayoutEffect(() => {
        const root = rootRef.current

        if (!root) return

        let frame = null

        const measure = () => {
            const width = root.clientWidth
            const mobile = window.innerWidth <= 768

            setMetrics(previous => {
                if (
                    previous.width === width &&
                    previous.mobile === mobile
                ) {
                    return previous
                }

                return { width, mobile }
            })

            refresh()
        }

        const handleScroll = () => {
            if (frame !== null) return

            frame = requestAnimationFrame(() => {
                frame = null
                refresh()
            })
        }

        const observer = new ResizeObserver(measure)

        observer.observe(root)

        window.addEventListener(
            'scroll',
            handleScroll,
            { passive: true }
        )

        window.addEventListener('resize', measure)

        measure()

        return () => {
            observer.disconnect()

            window.removeEventListener('scroll', handleScroll)
            window.removeEventListener('resize', measure)

            if (frame !== null) {
                cancelAnimationFrame(frame)
            }
        }
    }, [refresh])

    const layout = useMemo(() => {
        return buildLayout(
            groups,
            metrics.width,
            columns,
            metrics.mobile
        )
    }, [groups, metrics, columns])

    const visibleGroups = useMemo(() => {
        if (metrics.width <= 0) return []

        const start = Math.max(
            0,
            viewport.top - OVERSCAN
        )

        const end = viewport.bottom + OVERSCAN

        const result = []

        const firstIndex = findFirstGroup(
            layout.groups,
            start
        )

        for (
            let index = firstIndex;
            index < layout.groups.length;
            index++
        ) {
            const group = layout.groups[index]

            if (group.top >= end) break

            const firstRow = Math.max(
                0,
                Math.floor(
                    (start - group.gridTop) / layout.rowPitch
                )
            )

            const lastRow = Math.min(
                group.rowCount,
                Math.max(
                    0,
                    Math.ceil(
                        (end - group.gridTop) / layout.rowPitch
                    )
                )
            )

            const firstPhoto = firstRow * columns

            const lastPhoto = Math.min(
                group.photos.length,
                lastRow * columns
            )

            result.push({
                group,
                firstPhoto,
                lastPhoto
            })
        }

        return result
    }, [layout, viewport, columns, metrics.width])

    const getPhotoRect = useCallback((id) => {
        const root = rootRef.current

        if (!root || metrics.width <= 0) {
            return null
        }

        const position = layout.photoPositions.get(id)

        if (!position) return null

        const rootRect = root.getBoundingClientRect()

        const top = rootRect.top + position.top
        const left = rootRect.left + position.left

        return {
            top,
            left,
            width: layout.tileSize,
            height: layout.tileSize,
            right: left + layout.tileSize,
            bottom: top + layout.tileSize
        }
    }, [layout, metrics.width])

    const getVisibleAnchor = useCallback(() => {
        const root = rootRef.current

        if (!root || metrics.width <= 0) {
            return null
        }

        const rootRect = root.getBoundingClientRect()
        const visibleTop = getHeaderBottom()

        const localTop = visibleTop - rootRect.top

        const firstIndex = findFirstGroup(
            layout.groups,
            localTop
        )

        for (
            let index = firstIndex;
            index < layout.groups.length;
            index++
        ) {
            const group = layout.groups[index]

            let row = Math.max(
                0,
                Math.floor(
                    (localTop - group.gridTop) / layout.rowPitch
                )
            )

            const rowBottom =
                group.gridTop +
                row * layout.rowPitch +
                layout.tileSize

            if (rowBottom <= localTop) {
                row++
            }

            if (row >= group.rowCount) continue

            const photo = group.photos[row * columns]

            if (!photo) continue

            const rect = getPhotoRect(photo.id)

            if (!rect) continue

            if (rect.top >= window.innerHeight) {
                return null
            }

            return {
                id: photo.id,
                top: rect.top
            }
        }

        return null
    }, [
        layout,
        metrics.width,
        columns,
        getPhotoRect
    ])

    useImperativeHandle(ref, () => ({
        getPhotoRect,
        getVisibleAnchor,
        refresh,
        setViewportLocked,
        isReady: () => metrics.width > 0
    }), [
        getPhotoRect,
        getVisibleAnchor,
        refresh,
        setViewportLocked,
        metrics.width
    ])

    useLayoutEffect(() => {
        refresh()

        if (metrics.width > 0) {
            onLayoutReady?.()
        }
    }, [layout, metrics.width, refresh, onLayoutReady])

    return (
        <div
            ref={rootRef}
            className="virtual-photo-library"
            style={{
                height: metrics.width > 0
                    ? layout.height
                    : 0
            }}
        >
            {visibleGroups.map(({
                group,
                firstPhoto,
                lastPhoto
            }) => (
                <section
                    key={group.key}
                    className="photo-group virtual-photo-group"
                    style={{
                        top: group.top,
                        height: group.height,
                        '--virtual-heading-height':
                            `${layout.headingHeight}px`
                    }}
                >
                    <h2 title={group.label}>
                        {group.label}
                    </h2>

                    <div
                        className="photo-grid virtual-photo-grid"
                        style={{
                            top: layout.headingHeight,
                            left: layout.padding,
                            width: layout.gridWidth,
                            height: group.gridHeight
                        }}
                    >
                        {group.photos
                            .slice(firstPhoto, lastPhoto)
                            .map((photo, sliceIndex) => {
                                const index =
                                    firstPhoto + sliceIndex

                                const row = Math.floor(
                                    index / columns
                                )

                                const column = index % columns

                                return (
                                    <div
                                        key={photo.id}
                                        data-photo-id={photo.id}
                                        className="virtual-photo-tile"
                                        style={{
                                            top: row * layout.rowPitch,
                                            left: column * layout.rowPitch,
                                            width: layout.tileSize,
                                            height: layout.tileSize
                                        }}
                                    >
                                        <PhotoThumbnail
                                            photo={photo}
                                            selected={selectedIds.has(photo.id)}
                                            selectionMode={selectionMode}
                                            onClick={() => onPhotoClick(photo)}
                                        />
                                    </div>
                                )
                            })}
                    </div>
                </section>
            ))}
        </div>
    )
})

export default VirtualPhotoGrid
