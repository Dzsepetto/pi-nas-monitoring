import { useEffect, useRef, useState } from 'react'
import { ImageOff } from 'lucide-react'
import useAuthenticatedImage from '../../hooks/useAuthenticatedImage'
import './style/photoThumbnail.css'

const visibilityCallbacks = new Map()

let sharedObserver = null

function observeThumbnail(element, callback) {
    if (!sharedObserver) {
        sharedObserver = new IntersectionObserver(
            entries => {
                for (const entry of entries) {
                    visibilityCallbacks
                        .get(entry.target)
                        ?.(entry.isIntersecting)
                }
            },
            {
                root: null,
                rootMargin: '600px',
                threshold: 0
            }
        )
    }

    visibilityCallbacks.set(element, callback)

    sharedObserver.observe(element)

    return () => {
        sharedObserver?.unobserve(element)

        visibilityCallbacks.delete(element)

        if (visibilityCallbacks.size === 0) {
            sharedObserver?.disconnect()
            sharedObserver = null
        }
    }
}

function PhotoThumbnail({
    photo,
    selected = false,
    selectionMode = false,
    onClick
}) {
    const containerRef = useRef(null)

    const [isVisible, setIsVisible] = useState(false)

    const { imageUrl, loading, error } =
        useAuthenticatedImage(
            photo.id,
            'thumbnail',
            isVisible
        )

    useEffect(() => {
        const element = containerRef.current

        if (!element) return

        return observeThumbnail(element, setIsVisible)
    }, [])

    return (
        <button
            ref={containerRef}
            type="button"
            className={`photo-thumbnail ${selected ? 'selected' : ''}`}
            onClick={onClick}
            aria-label={photo.fileName}
        >
            {imageUrl ? (
                <img
                    src={imageUrl}
                    alt={photo.fileName}
                    decoding="async"
                    draggable={false}
                />
            ) : (
                <div
                    className={`photo-thumbnail-placeholder ${loading ? 'loading' : ''}`}
                >
                    {error && <ImageOff size={24} />}
                </div>
            )}

            {selectionMode && (
                <span className="photo-selection-indicator">
                    {selected && '✓'}
                </span>
            )}
        </button>
    )
}

export default PhotoThumbnail