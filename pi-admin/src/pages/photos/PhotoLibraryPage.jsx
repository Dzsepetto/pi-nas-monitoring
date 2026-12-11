import { useState, useEffect, useRef, useMemo, useCallback } from 'react'
import { Upload, Download, ImageOff, LoaderCircle, ZoomIn, ZoomOut } from 'lucide-react'
import { getPhotos } from '../../api/photoApi'
import PhotoThumbnail from '../../components/photos/PhotoThumbnail'
import usePhotoGridZoom from '../../hooks/usePhotoGridZoom'
import './style/photoLibraryPage.css'
import PhotoViewer from '../../components/photos/PhotoViewer'

const PAGE_SIZE = 100

function PhotoLibraryPage() {
    const { containerRef, columns, setColumns } = usePhotoGridZoom()
    
    const [photos, setPhotos] = useState([])
    const [totalCount, setTotalCount] = useState(0)
    const [hasMore, setHasMore] = useState(true)
    const [loading, setLoading] = useState(true)
    const [error, setError] = useState(null)

    const [selectionMode, setSelectionMode] = useState(false)
    const [selectedPhotos, setSelectedPhotos] = useState([])

    const [viewerIndex, setViewerIndex] = useState(null)

    const nextPageRef = useRef(1)
    const loadingRef = useRef(false)
    const hasMoreRef = useRef(true)
    const requestRef = useRef(null)
    const sentinelRef = useRef(null)
    
    const loadPhotos = useCallback(async () => {
        if (loadingRef.current || !hasMoreRef.current) {
            return
        }

        const controller = new AbortController()
        requestRef.current = controller
        loadingRef.current = true

        setLoading(true)
        setError(null)

        try {
            const data = await getPhotos(nextPageRef.current, PAGE_SIZE, controller.signal)
            
            if (!data || !Array.isArray(data.photos)) {
                throw new Error('Invalid photo API response.')
            }
            if (controller.signal.aborted) {
                return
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
                setError('Failed to load photos.')
            }
        } finally {
            if (requestRef.current === controller) {
                loadingRef.current = false
                requestRef.current = null
                setLoading(false)
            }
        }
    }, [])

    useEffect(() => {
        loadPhotos()

        return () => {
            const controller = requestRef.current

            requestRef.current = null
            loadingRef.current = false

            controller?.abort()
        }
    }, [loadPhotos])

    useEffect(() => {
        const sentinel = sentinelRef.current

        if (!sentinel || !hasMore || loading || error) {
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
    }, [hasMore, loading, error, loadPhotos])

    const groupedPhotos = useMemo(() => {
        const groups = new Map()

        photos.forEach(photo => {
            const date = new Date(photo.takenAt)
            const validDate = !Number.isNaN(date.getTime())

            const key = validDate ? `${date.getFullYear()}-${date.getMonth()}` : 'unknown'

            const label = validDate ? date.toLocaleDateString('en-US', {
                month: 'long',
                year: 'numeric'
            }) : 'Unknown date'

            if (!groups.has(key)) {
                groups.set(key, {
                    key,
                    label,
                    photos: []
                })
            }

            groups.get(key).photos.push(photo)
        })

        return Array.from(groups.values())
    }, [photos])

    const selectedIds = useMemo(() => new Set(selectedPhotos), [selectedPhotos])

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

        const index = photos.findIndex(item => item.id === photo.id)

        if (index !== -1) {
            setViewerIndex(index)
        }
    }

    const selectAll = () => {
        setSelectedPhotos(photos.map(photo => photo.id))
    }

    return (
       <div ref={containerRef} className="photo-library" style={{ '--photo-columns': columns }}>
            <div className="photo-library-toolbar">
                <div className="photo-library-heading">
                    <h1>Library</h1>
                    <p>{totalCount.toLocaleString('en-US')} photos</p>
                </div>

                <div className="photo-library-actions">
                  <div className="photo-zoom-controls">
                <button
                    type="button"
                    onClick={() => setColumns(previous => Math.min(8, previous + 1))}
                    disabled={columns === 8}
                    aria-label="Zoom out"
                >
                    <ZoomOut size={19} />
                </button>

                <button
                    type="button"
                    onClick={() => setColumns(previous => Math.max(2, previous - 1))}
                    disabled={columns === 2}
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
                            <button type="button" onClick={toggleSelectionMode}>
                                Select
                            </button>

                            <button type="button" className="photo-upload-button" disabled>
                                <Upload size={18} />
                                <span>Upload</span>
                            </button>
                        </>
                    )}
                </div>
            </div>

            {groupedPhotos.map(group => (
                <section className="photo-group" key={group.key}>
                    <h2>{group.label}</h2>

                    <div className="photo-grid">
                        {group.photos.map(photo => (
                            <PhotoThumbnail
                                key={photo.id}
                                photo={photo}
                                selected={selectedIds.has(photo.id)}
                                selectionMode={selectionMode}
                                onClick={() => handlePhotoClick(photo)}
                            />
                        ))}
                    </div>
                </section>
            ))}

            {!loading && !error && photos.length === 0 && (
                <div className="photo-library-empty">
                    <ImageOff size={40} />
                    <h2>No photos</h2>
                    <p>Your photo library is empty.</p>
                </div>
            )}

            {error && (
                <div className="photo-library-error">
                    <p>{error}</p>

                    <button type="button" onClick={loadPhotos}>
                        Try again
                    </button>
                </div>
            )}

            {loading && (
                <div className="photo-library-loading">
                    <LoaderCircle size={24} className="photo-loading-spinner" />
                    <span>Loading photos...</span>
                </div>
            )}

            {hasMore && <div ref={sentinelRef} className="photo-load-sentinel" />}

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
            {viewerIndex !== null && (
                <PhotoViewer
                    photos={photos}
                    initialIndex={viewerIndex}
                    onClose={() => setViewerIndex(null)}
                />
            )}
        </div>
    )
}

export default PhotoLibraryPage