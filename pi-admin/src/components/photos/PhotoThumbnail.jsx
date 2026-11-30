import { useEffect, useRef, useState } from 'react'
import { ImageOff } from 'lucide-react'
import useAuthenticatedImage from '../../hooks/useAuthenticatedImage'
import './style/photoThumbnail.css'

function PhotoThumbnail({ photo, selected = false, selectionMode = false, onClick }) {
    const containerRef = useRef(null)
    const [isVisible, setIsVisible] = useState(false)

    const { imageUrl, loading, error } = useAuthenticatedImage(photo.id, 'thumbnail', isVisible)

    useEffect(() => {
        const element = containerRef.current

        if (!element) {
            return
        }

        const observer = new IntersectionObserver(
            ([entry]) => {
                setIsVisible(entry.isIntersecting)
            },
            {
                root: null,
                rootMargin: '400px',
                threshold: 0
            }
        )

        observer.observe(element)

        return () => observer.disconnect()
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
                <div className={`photo-thumbnail-placeholder ${loading ? 'loading' : ''}`}>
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