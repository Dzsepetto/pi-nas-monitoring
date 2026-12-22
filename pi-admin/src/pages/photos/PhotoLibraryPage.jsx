import { useState, useEffect, useRef, useMemo, useCallback, useLayoutEffect } from 'react'
import { Upload, Download, ImageOff, LoaderCircle, ZoomIn, ZoomOut } from 'lucide-react'
import { getPhotos, getPhotoFolderPosition } from '../../api/photoApi'
import { createPortal } from 'react-dom'
import { useOutletContext } from 'react-router-dom'
import VirtualPhotoGrid from '../../components/photos/VirtualPhotoGrid'
import usePhotoGridZoom, {MIN_COLUMNS, MAX_COLUMNS} from '../../hooks/usePhotoGridZoom'
import PhotoViewer from '../../components/photos/PhotoViewer'
import PhotoFolderView from '../../components/photos/PhotoFolderView'
import './style/photoLibraryPage.css'
const PAGE_SIZE = 100
function formatFolderLabel(segments) {
    if (segments.length === 0) {
        return 'Library'
    }

    const [year, monthFolder, ...rest] = segments

    if (
        /^\d{4}$/.test(year) &&
        /^\d{6}$/.test(monthFolder ?? '') &&
        monthFolder.startsWith(year)
    ) {
        const month = Number(monthFolder.slice(4))

        if (month >= 1 && month <= 12) {
            const monthName = new Intl.DateTimeFormat('hu-HU', {
                month: 'long'
            }).format(new Date(Number(year), month - 1, 1))

            const capitalizedMonth =
                monthName.charAt(0).toUpperCase() +
                monthName.slice(1)

            const label = `${year}. ${capitalizedMonth}`

            return rest.length > 0
                ? `${label} / ${rest.join(' / ')}`
                : label
        }
    }

    return segments.join(' / ')
}

function PhotoLibraryPage() {
    const { headerActions, viewMode, setViewMode } = useOutletContext()
    const [folderPath, setFolderPath] = useState('')
    const [photos, setPhotos] = useState([])
    const [totalCount, setTotalCount] = useState(0)
    const [hasMore, setHasMore] = useState(true)
    const [hasPrevious, setHasPrevious] = useState(false)
    const [loading, setLoading] = useState(true)
    const [loadingPrevious, setLoadingPrevious] = useState(false)
    const [jumping, setJumping] = useState(false)
    const [error, setError] = useState(null)
    const [selectionMode, setSelectionMode] = useState(false)
    const [selectedPhotos, setSelectedPhotos] = useState([])
    const [viewerPhotoId, setViewerPhotoId] = useState(null)
    const virtualGridRef = useRef(null)
    const [gridLayoutVersion, setGridLayoutVersion] = useState(0)
    const handleGridLayoutReady = useCallback(() => {
        setGridLayoutVersion(previous => previous + 1)
    }, [])
    const {
        containerRef,
        columns,
        setColumns,
        isZooming,
        isGestureActive
    } = usePhotoGridZoom(
        viewMode === 'gallery' &&
        viewerPhotoId === null &&
        !jumping &&
        !loading &&
        !loadingPrevious,
        virtualGridRef
    )
    const nextPageRef = useRef(1)
    const previousPageRef = useRef(0)
    const loadingRef = useRef(false)
    const previousLoadingRef = useRef(false)
    const jumpingRef = useRef(false)
    const hasMoreRef = useRef(true)
    const requestRef = useRef(null)
    const previousRequestRef = useRef(null)
    const jumpRequestRef = useRef(null)
    const sentinelRef = useRef(null)
    const previousSentinelRef = useRef(null)
    const scrollTargetRef = useRef(null)
    const scrollAnchorRef = useRef(null)
    const retryActionRef = useRef(null)

    const loadPhotos = useCallback(async () => {
        if (isGestureActive() || loadingRef.current || !hasMoreRef.current || jumpingRef.current || previousLoadingRef.current) {
            return
        }
        const controller = new AbortController()
        requestRef.current = controller
        loadingRef.current = true
        setLoading(true)
        setError(null)
        try {
            const data = await getPhotos(nextPageRef.current, PAGE_SIZE, controller.signal)
            if (controller.signal.aborted) return
            if (!data || !Array.isArray(data.photos)) {
                throw new Error('Invalid photo API response.')
            }
            setPhotos(previous => {
                const existingIds = new Set(previous.map(photo => photo.id))
                const newPhotos = data.photos.filter(photo => !existingIds.has(photo.id))
                return [...previous, ...newPhotos]
            })
            setTotalCount(data.totalCount)
            setHasMore(data.hasMore)
            hasMoreRef.current = data.hasMore
            nextPageRef.current++
        } catch (err) {
            if (!controller.signal.aborted) {
                console.error('Failed to load photos:', err)
                retryActionRef.current = loadPhotos
                setError('Failed to load photos.')
            }
        } finally {
            if (requestRef.current === controller) {
                requestRef.current = null
                loadingRef.current = false
                setLoading(false)
            }
        }
    }, [isGestureActive])

    const loadPreviousPhotos = useCallback(async () => {
        if (isGestureActive() || previousLoadingRef.current || loadingRef.current || jumpingRef.current || previousPageRef.current < 1) {
            return
        }
        const controller = new AbortController()
        previousRequestRef.current = controller
        previousLoadingRef.current = true
        setLoadingPrevious(true)
        setError(null)
        try {
            const data = await getPhotos(previousPageRef.current, PAGE_SIZE, controller.signal)
            if (controller.signal.aborted) return
            if (!data || !Array.isArray(data.photos)) {
                throw new Error('Invalid photo API response.')
            }
            scrollAnchorRef.current =
                virtualGridRef.current?.getVisibleAnchor() ?? null
            setPhotos(previous => {
                const existingIds = new Set(previous.map(photo => photo.id))
                const newPhotos = data.photos.filter(photo => !existingIds.has(photo.id))
                return [...newPhotos, ...previous]
            })
            previousPageRef.current--
            setHasPrevious(previousPageRef.current > 0)
            setTotalCount(data.totalCount)
        } catch (err) {
            if (!controller.signal.aborted) {
                console.error('Failed to load previous photos:', err)
                retryActionRef.current = loadPreviousPhotos
                setError('Failed to load previous photos.')
            }
        } finally {
            if (previousRequestRef.current === controller) {
                previousRequestRef.current = null
                previousLoadingRef.current = false
                setLoadingPrevious(false)
            }
        }
    }, [isGestureActive])

    const handleOpenFolderGallery = async (path) => {
        jumpRequestRef.current?.abort()
        requestRef.current?.abort()
        previousRequestRef.current?.abort()
        requestRef.current = null
        previousRequestRef.current = null
        loadingRef.current = false
        previousLoadingRef.current = false
        scrollAnchorRef.current = null
        scrollTargetRef.current = null
        const controller = new AbortController()
        jumpRequestRef.current = controller
        jumpingRef.current = true
        setJumping(true)
        setLoading(true)
        setLoadingPrevious(false)
        setError(null)
        setSelectionMode(false)
        setSelectedPhotos([])
        setViewerPhotoId(null)
        setHasPrevious(false)
        setHasMore(false)
        setPhotos([])
        setViewMode('gallery')
        hasMoreRef.current = false
        previousPageRef.current = 0
        try {
            const position = await getPhotoFolderPosition(path, PAGE_SIZE, controller.signal)
            if (controller.signal.aborted) return
            if (!position || !Number.isInteger(position.page) || position.page < 1 || !position.firstPhotoId) {
                throw new Error('Invalid folder position response.')
            }
            const data = await getPhotos(position.page, PAGE_SIZE, controller.signal)
            if (controller.signal.aborted) return
            if (!data || !Array.isArray(data.photos)) {
                throw new Error('Invalid photo API response.')
            }
            const targetPhoto = data.photos.find(photo => photo.id === position.firstPhotoId)
            if (!targetPhoto) {
                throw new Error('Target photo not found on the requested page.')
            }
            nextPageRef.current = position.page + 1
            previousPageRef.current = position.page - 1
            hasMoreRef.current = data.hasMore
            scrollTargetRef.current = position.firstPhotoId
            setTotalCount(data.totalCount)
            setHasMore(data.hasMore)
            setHasPrevious(position.page > 1)
            setPhotos(data.photos)
        } catch (err) {
            if (!controller.signal.aborted) {
                console.error('Failed to open folder:', err)
                retryActionRef.current = () => handleOpenFolderGallery(path)
                setError('Failed to open folder.')
            }
        } finally {
            if (jumpRequestRef.current === controller) {
                jumpRequestRef.current = null
                jumpingRef.current = false
                setJumping(false)
                setLoading(false)
            }
        }
    }

    useEffect(() => {
        loadPhotos()
        return () => {
            const controller = requestRef.current
            const previousController = previousRequestRef.current
            const jumpController = jumpRequestRef.current
            requestRef.current = null
            previousRequestRef.current = null
            jumpRequestRef.current = null
            loadingRef.current = false
            previousLoadingRef.current = false
            jumpingRef.current = false
            controller?.abort()
            previousController?.abort()
            jumpController?.abort()
        }
    }, [loadPhotos])

    useEffect(() => {
        const sentinel = sentinelRef.current
        if (
            viewMode !== 'gallery' ||
            !sentinel ||
            !hasMore ||
            loading ||
            loadingPrevious ||
            jumping ||
            error ||
            isZooming ||
            viewerPhotoId !== null
        ) {
            return
        }
        const observer = new IntersectionObserver(([entry]) => {
            if (entry.isIntersecting) {
                loadPhotos()
            }
        }, {
            root: null,
            rootMargin: '600px',
            threshold: 0
        })
        observer.observe(sentinel)
        return () => observer.disconnect()
    }, [
        hasMore,
        loading,
        loadingPrevious,
        jumping,
        error,
        loadPhotos,
        viewMode,
        viewerPhotoId,
        isZooming
    ])

    useEffect(() => {
        const sentinel = previousSentinelRef.current
        if (
            viewMode !== 'gallery' ||
            !sentinel ||
            !hasPrevious ||
            loading ||
            loadingPrevious ||
            jumping ||
            error ||
            isZooming ||
            viewerPhotoId !== null
        ) {
            return
        }
        const observer = new IntersectionObserver(([entry]) => {
            if (entry.isIntersecting) {
                loadPreviousPhotos()
            }
        }, {
            root: null,
            rootMargin: '600px',
            threshold: 0
        })
        observer.observe(sentinel)
        return () => observer.disconnect()
    }, [
        viewMode,
        hasPrevious,
        loading,
        loadingPrevious,
        jumping,
        error,
        loadPreviousPhotos,
        viewerPhotoId,
        isZooming
    ])

    const groupedPhotos = useMemo(() => {
        const groups = []
        photos.forEach(photo => {
            const relativePath = photo.relativePath.replace(/\\/g, '/')
            const segments = relativePath.split('/')
            segments.pop()
            const path = segments.join('/')
            const label = formatFolderLabel(segments)
            const lastGroup = groups.at(-1)
            if (lastGroup && lastGroup.path === path) {
                lastGroup.photos.push(photo)
            } else {
                groups.push({
                    key: `${path}:${photo.id}`,
                    path,
                    label,
                    photos: [photo]
                })
            }
        })
        return groups
    }, [photos])

    const selectedIds = useMemo(() => new Set(selectedPhotos), [selectedPhotos])

    const viewerIndex = useMemo(() => {
        if (viewerPhotoId === null) return -1
        return photos.findIndex(photo => photo.id === viewerPhotoId)
    }, [photos, viewerPhotoId])

    useLayoutEffect(() => {
        if (
            viewMode !== 'gallery' ||
            jumping ||
            !virtualGridRef.current?.isReady()
        ) {
            return
        }
        const grid = virtualGridRef.current
        if (scrollTargetRef.current !== null) {
            const rect = grid.getPhotoRect(scrollTargetRef.current)
            if (rect) {
                const headerHeight =
                    document.querySelector('.photos-header')
                        ?.getBoundingClientRect().bottom || 0
                const top =
                    rect.top +
                    window.scrollY -
                    headerHeight -
                    16
                window.scrollTo({
                    top: Math.max(0, top),
                    behavior: 'instant'
                })
                scrollTargetRef.current = null
                grid.refresh()
            }
            return
        }
        if (scrollAnchorRef.current) {
            const anchor = scrollAnchorRef.current
            const rect = grid.getPhotoRect(anchor.id)
            if (rect) {
                const difference = rect.top - anchor.top
                window.scrollBy({
                    top: difference,
                    behavior: 'instant'
                })
                scrollAnchorRef.current = null
                grid.refresh()
            }
        }
    }, [
        photos,
        viewMode,
        jumping,
        gridLayoutVersion
    ])

    useEffect(() => {
        if (viewMode === 'folders') {
            setSelectionMode(false)
            setSelectedPhotos([])
            setViewerPhotoId(null)
            scrollAnchorRef.current = null
            window.scrollTo({ top: 0, behavior: 'instant' })
        }
    }, [viewMode])

    const toggleSelectionMode = () => {
        setSelectionMode(previous => !previous)
        setSelectedPhotos([])
    }

    const handlePhotoClick = (photo) => {
        if (selectionMode) {
            setSelectedPhotos(previous => previous.includes(photo.id)
                ? previous.filter(id => id !== photo.id)
                : [...previous, photo.id]
            )
            return
        }
        setViewerPhotoId(photo.id)
    }

    const selectAll = () => {
        setSelectedPhotos(photos.map(photo => photo.id))
    }

    const handleFolderPathChange = (path) => {
        setFolderPath(path)
        window.scrollTo({ top: 0, behavior: 'instant' })
    }

    const handleRetry = () => {
        if (retryActionRef.current) {
            retryActionRef.current()
        } else {
            loadPhotos()
        }
    }

    if (viewMode === 'folders') {
        return (
            <PhotoFolderView
                path={folderPath}
                onPathChange={handleFolderPathChange}
                onOpenGallery={handleOpenFolderGallery}
            />
        )
    }

    return (
        <div ref={containerRef} className={`photo-library ${isZooming ? 'is-zooming' : ''}`} style={{ '--photo-columns': columns }}>
            <div className="photo-library-toolbar">
                <div className="photo-library-heading">
                    <h1>Library</h1>
                    <p>{totalCount.toLocaleString('en-US')} photos</p>
                </div>
            </div>
            {headerActions && createPortal(
                <div className="photo-library-actions">
                    <div className="photo-zoom-controls">
                        <button
                            type="button"
                            onClick={() => setColumns(previous =>
                                Math.min(MAX_COLUMNS, previous + 1)
                            )}
                            disabled={columns >= MAX_COLUMNS}
                            aria-label="Zoom out"
                        >
                            <ZoomOut size={19} />
                        </button>

                        <button
                            type="button"
                            onClick={() => setColumns(previous =>
                                Math.max(MIN_COLUMNS, previous - 1)
                            )}
                            disabled={columns <= MIN_COLUMNS}
                            aria-label="Zoom in"
                        >
                            <ZoomIn size={19} />
                        </button>
                    </div>
                    {selectionMode ? (
                        <>
                            <button type="button" onClick={selectAll}>
                                Select loaded
                            </button>
                            <button type="button" onClick={toggleSelectionMode}>
                                Cancel
                            </button>
                        </>
                    ) : (
                        <>
                            <button type="button" onClick={toggleSelectionMode} disabled={jumping}>
                                Select
                            </button>
                            <button
                                type="button"
                                className="photo-upload-button"
                                disabled
                                aria-label="Upload photos"
                            >
                                <Upload size={18} />
                                <span>Upload</span>
                            </button>
                        </>
                    )}
                </div>,
                headerActions
            )}
            {hasPrevious && (
                <div ref={previousSentinelRef} className="photo-load-sentinel" />
            )}
            <VirtualPhotoGrid
                ref={virtualGridRef}
                groups={groupedPhotos}
                columns={columns}
                selectedIds={selectedIds}
                selectionMode={selectionMode}
                onPhotoClick={handlePhotoClick}
                onLayoutReady={handleGridLayoutReady}
            />
            {!loading && !jumping && !error && photos.length === 0 && (
                <div className="photo-library-empty">
                    <ImageOff size={40} />
                    <h2>No photos</h2>
                    <p>Your photo library is empty.</p>
                </div>
            )}
            {error && (
                <div className="photo-library-error">
                    <p>{error}</p>
                    <button type="button" onClick={handleRetry}>
                        Try again
                    </button>
                </div>
            )}
            {(loading || loadingPrevious || jumping) && (
                <div className="photo-library-loading">
                    <LoaderCircle size={24} className="photo-loading-spinner" />
                    <span>
                        {jumping
                            ? 'Opening folder...'
                            : loadingPrevious
                                ? 'Loading previous photos...'
                                : 'Loading photos...'}
                    </span>
                </div>
            )}
            {hasMore && (
                <div ref={sentinelRef} className="photo-load-sentinel" />
            )}
            {photos.length > 0 && (
                <div className="photo-library-progress">
                    {photos.length.toLocaleString('en-US')} / {totalCount.toLocaleString('en-US')} photos loaded
                </div>
            )}
            {selectionMode && (
                <div className="photo-selection-toolbar">
                    <span>{selectedPhotos.length} selected</span>
                    <button type="button" disabled>
                        <Download size={18} />
                        Download
                    </button>
                </div>
            )}
            {viewerIndex !== -1 && (
                <PhotoViewer
                    key={viewerPhotoId}
                    photos={photos}
                    initialIndex={viewerIndex}
                    onClose={() => setViewerPhotoId(null)}
                />
            )}
        </div>
    )
}
export default PhotoLibraryPage
