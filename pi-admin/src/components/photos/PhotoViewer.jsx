import { useState, useEffect, useRef } from 'react'
import { createPortal } from 'react-dom'
import { X, ChevronLeft, ChevronRight, Download, ZoomIn, Info} from 'lucide-react'
import { TransformWrapper, TransformComponent} from 'react-zoom-pan-pinch'
import { downloadPhoto } from '../../api/photoApi'

import useAuthenticatedImage from '../../hooks/useAuthenticatedImage'

import './style/photoViewer.css'

const FILMSTRIP_RADIUS = 10

function FilmstripThumbnail({ photo, index, active, selectedThumbnail, onSelect }) {
    const { imageUrl } = useAuthenticatedImage(photo.id, 'thumbnail')

    return (
        <button
            type="button"
            ref={active ? selectedThumbnail : null}
            className={`photo-filmstrip-item ${active ? 'active' : ''}`}
            onClick={() => onSelect(index)}
            aria-label={`Open photo ${index + 1}`}
            aria-current={active}
        >
            {imageUrl && (
                <img src={imageUrl} alt="" draggable={false} />
            )}
        </button>
    )
}

function PhotoViewer({ photos, initialIndex, onClose }) {
  const [currentIndex, setCurrentIndex] = useState(initialIndex)
  const [showInfo, setShowInfo] = useState(false)
  const [isZoomed, setIsZoomed] = useState(false)
  const [isDownloading, setIsDownloading] = useState(false)
  const [downloadError, setDownloadError] = useState(null)


  const touchStart = useRef(null)
  const selectedThumbnail = useRef(null)
  const transformRef = useRef(null)

  const photo = photos[currentIndex]
  const filmstripStart = Math.max(0, currentIndex - FILMSTRIP_RADIUS)
  const filmstripEnd = Math.min(photos.length, currentIndex + FILMSTRIP_RADIUS + 1)
  const filmstripPhotos = photos.slice(filmstripStart, filmstripEnd)

  const { imageUrl, loading, error } = useAuthenticatedImage(photo?.id, 'preview')

  function previousPhoto() {
    setCurrentIndex((current) => Math.max(0, current - 1))
  }

  function nextPhoto() {
    setCurrentIndex((current) =>
      Math.min(photos.length - 1, current + 1)
    )
  }

  useEffect(() => {
    const previousOverflow = document.body.style.overflow

    document.body.style.overflow = 'hidden'

    return () => {
      document.body.style.overflow = previousOverflow
    }
  }, [])

  useEffect(() => {
    function handleKeyDown(e) {
      switch (e.key) {
        case 'Escape':
          onClose()
          break

        case 'ArrowLeft':
          setCurrentIndex((current) =>
            Math.max(0, current - 1)
          )
          break

        case 'ArrowRight':
          setCurrentIndex((current) =>
            Math.min(photos.length - 1, current + 1)
          )
          break

        default:
          break
      }
    }

    window.addEventListener('keydown', handleKeyDown)

    return () => {
      window.removeEventListener('keydown', handleKeyDown)
    }
  }, [onClose, photos.length])

  useEffect(() => {
    setIsZoomed(false)
    touchStart.current = null

    selectedThumbnail.current?.scrollIntoView({
      behavior: 'smooth',
      block: 'nearest',
      inline: 'center'
    })
  }, [currentIndex])

  function handleTouchStart(e) {
    if (e.touches.length !== 1 || isZoomed) {
      touchStart.current = null
      return
    }

    touchStart.current = {
      x: e.touches[0].clientX,
      y: e.touches[0].clientY
    }
  }

  function handleTouchMove(e) {
    if (e.touches.length > 1) {
      touchStart.current = null
    }
  }

  function handleTouchEnd(e) {
    if (!touchStart.current || isZoomed) {
      touchStart.current = null
      return
    }

    const deltaX =
      touchStart.current.x - e.changedTouches[0].clientX

    const deltaY =
      touchStart.current.y - e.changedTouches[0].clientY

    if (
      Math.abs(deltaX) > 60 &&
      Math.abs(deltaX) > Math.abs(deltaY)
    ) {
      if (deltaX > 0) {
        nextPhoto()
      } else {
        previousPhoto()
      }
    }

    touchStart.current = null
  }

  function handleZoom() {
    if (isZoomed) {
      transformRef.current?.resetTransform()
    } else {
      transformRef.current?.zoomIn(0.8)
    }
  }

  async function handleDownload() {
      if (!photo || isDownloading) return

      setIsDownloading(true)
      setDownloadError(null)

      let objectUrl = null
      let link = null

      try {
          const blob = await downloadPhoto(photo.id)

          objectUrl = URL.createObjectURL(blob)
          link = document.createElement('a')
          link.href = objectUrl
          link.download = photo.fileName || `photo-${photo.id}`

          document.body.appendChild(link)
          link.click()
      } catch (error) {
          console.error('Photo download failed:', error)
          setDownloadError('Failed to download photo.')
      } finally {
          link?.remove()

          if (objectUrl) {
              setTimeout(() => URL.revokeObjectURL(objectUrl), 1000)
          }

          setIsDownloading(false)
      }
  }

  if (!photo) {
    return null
  }

  const date = new Date(photo.takenAt)

  const formattedDate = date.toLocaleDateString('en-US', {
    year: 'numeric',
    month: 'long',
    day: 'numeric'
  })

  const formattedTime = date.toLocaleTimeString('en-US', {
    hour: '2-digit',
    minute: '2-digit'
  })

  return createPortal(
    <div
      className="photo-viewer"
      role="dialog"
      aria-modal="true"
      aria-label="Photo viewer"
    >
      <header className="photo-viewer-header">
        <button
          type="button"
          className="photo-viewer-button"
          onClick={onClose}
          aria-label="Close viewer"
          autoFocus
        >
          <ChevronLeft size={28} />
        </button>

        <div className="photo-viewer-date">
          <strong>{formattedDate}</strong>
          <span>{formattedTime}</span>
        </div>

        <button
          type="button"
          className="photo-viewer-button"
          onClick={onClose}
          aria-label="Close viewer"
        >
          <X size={24} />
        </button>
      </header>

      <div
        className="photo-viewer-stage"
        onTouchStart={handleTouchStart}
        onTouchMove={handleTouchMove}
        onTouchEnd={handleTouchEnd}
        onTouchCancel={() => {
          touchStart.current = null
        }}
      >
        <TransformWrapper
          key={photo.id}
          ref={transformRef}
          initialScale={1}
          minScale={1}
          maxScale={5}
          centerOnInit
          doubleClick={{ mode: 'toggle', step: 2 }}
          panning={{ disabled: !isZoomed }}
          onTransformed={(_, state) => {
            setIsZoomed(state.scale > 1.01)
          }}
        >
          <TransformComponent
            wrapperClass="photo-zoom-wrapper"
            contentClass="photo-zoom-content"
          >
           {imageUrl ? (
                <img
                    className="photo-viewer-image"
                    src={imageUrl}
                    alt={photo.fileName || 'Photo'}
                    draggable={false}
                />
            ) : (
                <div>
                    {error ? 'Failed to load photo.' : loading ? 'Loading photo...' : ''}
                </div>
            )}
          </TransformComponent>
        </TransformWrapper>

        {!isZoomed && (
          <>
            <button
              type="button"
              className="photo-viewer-arrow previous"
              onClick={previousPhoto}
              disabled={currentIndex === 0}
              aria-label="Previous photo"
            >
              <ChevronLeft size={32} />
            </button>

            <button
              type="button"
              className="photo-viewer-arrow next"
              onClick={nextPhoto}
              disabled={currentIndex === photos.length - 1}
              aria-label="Next photo"
            >
              <ChevronRight size={32} />
            </button>
          </>
        )}
      </div>

      {showInfo && (
        <div className="photo-viewer-info">
          <strong>Photo information</strong>
          <span>{photo.fileName || `Photo ${photo.id}`}</span>
          <span>{formattedDate}</span>
          <span>{formattedTime}</span>
        </div>
      )}

      <footer className="photo-viewer-footer">
        <div className="photo-viewer-counter">
          {currentIndex + 1} / {photos.length}
        </div>

        <div className="photo-viewer-filmstrip">
            {filmstripPhotos.map((item, index) => (
                <FilmstripThumbnail
                    key={item.id}
                    photo={item}
                    index={filmstripStart + index}
                    active={filmstripStart + index === currentIndex}
                    selectedThumbnail={selectedThumbnail}
                    onSelect={setCurrentIndex}
                />
            ))}
        </div>
        {downloadError && (
            <div role="alert">
                {downloadError}
            </div>
        )}
        <div className="photo-viewer-toolbar">
          <button
              type="button"
              className="photo-viewer-button"
              onClick={handleDownload}
              disabled={isDownloading}
              aria-label={isDownloading ? 'Downloading photo' : 'Download photo'}
              aria-busy={isDownloading}
          >
              <Download size={24} />
          </button>

          <button
            type="button"
            className="photo-viewer-button"
            onClick={previousPhoto}
            disabled={currentIndex === 0}
            aria-label="Previous photo"
          >
            <ChevronLeft size={26} />
          </button>

          <button
            type="button"
            className="photo-viewer-button"
            onClick={handleZoom}
            aria-label="Toggle zoom"
          >
            <ZoomIn size={24} />
          </button>

          <button
            type="button"
            className="photo-viewer-button"
            onClick={nextPhoto}
            disabled={currentIndex === photos.length - 1}
            aria-label="Next photo"
          >
            <ChevronRight size={26} />
          </button>

          <button
            type="button"
            className={`photo-viewer-button ${
              showInfo ? 'active' : ''
            }`}
            onClick={() => setShowInfo((current) => !current)}
            aria-label="Photo information"
            aria-pressed={showInfo}
          >
            <Info size={24} />
          </button>
        </div>
      </footer>
    </div>,
    document.body
  )
}

export default PhotoViewer