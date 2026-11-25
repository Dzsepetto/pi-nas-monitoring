import { useState, useEffect, useRef } from 'react'
import { createPortal } from 'react-dom'
import {
  X,
  ChevronLeft,
  ChevronRight,
  Download,
  ZoomIn,
  Info
} from 'lucide-react'
import {
  TransformWrapper,
  TransformComponent
} from 'react-zoom-pan-pinch'

import './style/photoViewer.css'

function PhotoViewer({ photos, initialIndex, onClose }) {
  const [currentIndex, setCurrentIndex] = useState(initialIndex)
  const [showInfo, setShowInfo] = useState(false)
  const [isZoomed, setIsZoomed] = useState(false)

  const touchStart = useRef(null)
  const selectedThumbnail = useRef(null)
  const transformRef = useRef(null)

  const photo = photos[currentIndex]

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

  useEffect(() => {
    const nearbyPhotos = [
      photos[currentIndex - 1],
      photos[currentIndex + 1]
    ]

    nearbyPhotos.forEach((item) => {
      if (!item) return

      const image = new Image()
      image.src = item.originalUrl || item.thumbnailUrl
    })
  }, [currentIndex, photos])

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

  function downloadPhoto() {
    const link = document.createElement('a')

    link.href = photo.originalUrl || photo.thumbnailUrl
    link.download = photo.fileName || `photo-${photo.id}.jpg`

    document.body.appendChild(link)
    link.click()
    link.remove()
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
            <img
              className="photo-viewer-image"
              src={photo.originalUrl || photo.thumbnailUrl}
              alt={photo.fileName || 'Photo'}
              draggable={false}
            />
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
          {photos.map((item, index) => (
            <button
              type="button"
              key={item.id}
              ref={
                index === currentIndex
                  ? selectedThumbnail
                  : null
              }
              className={`photo-filmstrip-item ${
                index === currentIndex ? 'active' : ''
              }`}
              onClick={() => setCurrentIndex(index)}
              aria-label={`Open photo ${index + 1}`}
              aria-current={index === currentIndex}
            >
              <img
                src={item.thumbnailUrl}
                alt=""
                loading="lazy"
                draggable={false}
              />
            </button>
          ))}
        </div>

        <div className="photo-viewer-toolbar">
          <button
            type="button"
            className="photo-viewer-button"
            onClick={downloadPhoto}
            aria-label="Download photo"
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