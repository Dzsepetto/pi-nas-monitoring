import { useState, useEffect, useRef, useCallback } from 'react'
import { createPortal } from 'react-dom'
import { X, ChevronLeft, ChevronRight, Download, ZoomIn, Info} from 'lucide-react'
import { TransformWrapper, TransformComponent} from 'react-zoom-pan-pinch'
import { downloadPhoto } from '../../api/photoApi'

import useAuthenticatedImage from '../../hooks/useAuthenticatedImage'

import './style/photoViewer.css'

const FILMSTRIP_RADIUS = 10
const SWIPE_DURATION = 300

// Each mounted slide owns its preview URL. Its URL stays valid until unmount.
function PhotoViewerSlide({
    photo, active, incoming, outgoing, awaiting,
    direction, isZoomed, transformRef, setIsZoomed, onReady
}) {
    const { imageUrl, error } = useAuthenticatedImage(photo.id, 'preview')
    const [loadedUrl, setLoadedUrl] = useState(null)
    const [brokenUrl, setBrokenUrl] = useState(null)

    const failed = Boolean(error || (imageUrl && brokenUrl === imageUrl))
    const ready = Boolean(imageUrl && loadedUrl === imageUrl) || failed

    useEffect(() => {
        if (awaiting && ready) onReady(photo.id)
    }, [awaiting, ready, onReady, photo.id])

    const className = [
        'photo-viewer-slide',
        active && 'is-current',
        incoming && 'is-incoming',
        outgoing && 'is-outgoing'
    ].filter(Boolean).join(' ')

    return (
        <div
            className={className}
            aria-hidden={!active}
            style={{
                '--photo-slide-in': `${direction * 100}%`,
                '--photo-slide-out': `${-direction * 100}%`,
                '--photo-swipe-duration': `${SWIPE_DURATION}ms`
            }}
        >
            <TransformWrapper
                ref={active ? transformRef : undefined}
                initialScale={1}
                minScale={1}
                maxScale={5}
                centerOnInit
                doubleClick={{ mode: 'toggle', step: 2 }}
                panning={{ disabled: !active || !isZoomed }}
                onTransformed={(_, state) => {
                    if (active) setIsZoomed(state.scale > 1.01)
                }}
            >
                <TransformComponent
                    wrapperClass="photo-zoom-wrapper"
                    contentClass="photo-zoom-content"
                >
                    {imageUrl && !failed ? (
                        <img
                            className="photo-viewer-image"
                            src={imageUrl}
                            alt={photo.fileName || 'Photo'}
                            draggable={false}
                            onLoad={() => setLoadedUrl(imageUrl)}
                            onError={() => setBrokenUrl(imageUrl)}
                        />
                    ) : (
                        <div>{failed ? 'Failed to load photo.' : 'Loading photo...'}</div>
                    )}
                </TransformComponent>
            </TransformWrapper>
        </div>
    )
}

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
  const [transition, setTransition] = useState(null)
  const navigationLock = useRef(false)


  const touchStart = useRef(null)
  const selectedThumbnail = useRef(null)
  const transformRef = useRef(null)

  const photo = photos[currentIndex]
  const filmstripStart = Math.max(0, currentIndex - FILMSTRIP_RADIUS)
  const filmstripEnd = Math.min(photos.length, currentIndex + FILMSTRIP_RADIUS + 1)
  const filmstripPhotos = photos.slice(filmstripStart, filmstripEnd)

  // The current slide and its neighbours remain mounted for instant swipes.
  // A non-adjacent filmstrip target is mounted on demand.
  const slideIndices = [...new Set([
    currentIndex - 1,
    currentIndex,
    currentIndex + 1,
    transition?.targetIndex
  ])].filter(index => Number.isInteger(index) && index >= 0 && index < photos.length)

  const goToPhoto = useCallback((index) => {
    if (
      navigationLock.current ||
      index === currentIndex ||
      index < 0 ||
      index >= photos.length ||
      !photos[index]
    ) return

    navigationLock.current = true
    touchStart.current = null
    transformRef.current?.resetTransform(0)
    setIsZoomed(false)

    setTransition({
      targetIndex: index,
      targetId: photos[index].id,
      direction: index > currentIndex ? 1 : -1,
      phase: 'loading'
    })
  }, [currentIndex, photos])

  function previousPhoto() {
    goToPhoto(currentIndex - 1)
  }

  function nextPhoto() {
    goToPhoto(currentIndex + 1)
  }

  const handleSlideReady = useCallback((id) => {
    setTransition(previous =>
      previous?.targetId === id && previous.phase === 'loading'
        ? { ...previous, phase: 'animating' }
        : previous
    )
  }, [])

  useEffect(() => {
    if (transition?.phase !== 'animating') return

    const reducedMotion = window.matchMedia('(prefers-reduced-motion: reduce)').matches

    const timer = setTimeout(() => {
      setCurrentIndex(transition.targetIndex)
      setTransition(null)
      navigationLock.current = false
    }, reducedMotion ? 0 : SWIPE_DURATION + 40)

    return () => clearTimeout(timer)
  }, [transition])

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
          goToPhoto(currentIndex - 1)
          break

        case 'ArrowRight':
          goToPhoto(currentIndex + 1)
          break

        default:
          break
      }
    }

    window.addEventListener('keydown', handleKeyDown)

    return () => {
      window.removeEventListener('keydown', handleKeyDown)
    }
  }, [onClose, currentIndex, goToPhoto])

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
    if (e.touches.length !== 1 || isZoomed || navigationLock.current) {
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
    if (!touchStart.current || isZoomed || navigationLock.current) {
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
    if (navigationLock.current) return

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
        {slideIndices.map(index => {
          const item = photos[index]
          const active = index === currentIndex
          const target = transition?.targetId === item.id
          const animating = transition?.phase === 'animating'

          return (
            <PhotoViewerSlide
              key={item.id}
              photo={item}
              active={active}
              incoming={target && animating}
              outgoing={active && animating}
              awaiting={target && transition?.phase === 'loading'}
              direction={transition?.direction ?? 1}
              isZoomed={isZoomed}
              transformRef={transformRef}
              setIsZoomed={setIsZoomed}
              onReady={handleSlideReady}
            />
          )
        })}

        {transition?.phase === 'loading' && (
          <span className="photo-viewer-preparing" role="status">
            Loading photo…
          </span>
        )}

        {!isZoomed && (
          <>
            <button
              type="button"
              className="photo-viewer-arrow previous"
              onClick={previousPhoto}
              disabled={currentIndex === 0 || Boolean(transition)}
              aria-label="Previous photo"
            >
              <ChevronLeft size={32} />
            </button>

            <button
              type="button"
              className="photo-viewer-arrow next"
              onClick={nextPhoto}
              disabled={currentIndex === photos.length - 1 || Boolean(transition)}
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
                    onSelect={goToPhoto}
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
              disabled={isDownloading || Boolean(transition)}
              aria-label={isDownloading ? 'Downloading photo' : 'Download photo'}
              aria-busy={isDownloading}
          >
              <Download size={24} />
          </button>

          <button
            type="button"
            className="photo-viewer-button"
            onClick={previousPhoto}
            disabled={currentIndex === 0 || Boolean(transition)}
            aria-label="Previous photo"
          >
            <ChevronLeft size={26} />
          </button>

          <button
            type="button"
            className="photo-viewer-button"
            onClick={handleZoom}
            disabled={Boolean(transition)}
            aria-label="Toggle zoom"
          >
            <ZoomIn size={24} />
          </button>

          <button
            type="button"
            className="photo-viewer-button"
            onClick={nextPhoto}
            disabled={currentIndex === photos.length - 1 || Boolean(transition)}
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