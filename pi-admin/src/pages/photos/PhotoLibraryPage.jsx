import {
  useState,
  useMemo,
  useCallback,
  useEffect,
  useRef
} from 'react'

import {
  Upload,
  Download,
  ImageOff
} from 'lucide-react'

import PhotoViewer from '../../components/photos/PhotoViewer'
import PhotoUpload from '../../components/photos/PhotoUPload'
import { downloadPhotos } from '../../utils/photoDownload'

import './style/photoLibraryPage.css'

const mockPhotos = Array.from({ length: 5 }, (_, index) => ({
  id: index + 1,
  fileName: `photo${index + 1}.jpg`,
  takenAt: new Date(
    2026,
    index < 3 ? 10 : 9,
    20 - index
  ).toISOString(),
  thumbnailUrl: `/test-photos/photo${index + 1}.jpg`,
  originalUrl: `/test-photos/photo${index + 1}.jpg`
}))

function PhotoLibraryPage() {
  const [photos, setPhotos] = useState(mockPhotos)
  const [selectionMode, setSelectionMode] = useState(false)
  const [selectedPhotos, setSelectedPhotos] = useState([])
  const [viewerIndex, setViewerIndex] = useState(null)
  const [showUpload, setShowUpload] = useState(false)
  const [downloading, setDownloading] = useState(false)
  const [error, setError] = useState(null)

  const localPhotoUrls = useRef(new Set())

  useEffect(() => {
    return () => {
      localPhotoUrls.current.forEach((url) => {
        URL.revokeObjectURL(url)
      })

      localPhotoUrls.current.clear()
    }
  }, [])

  const sortedPhotos = useMemo(() => {
    return [...photos].sort(
      (a, b) => new Date(b.takenAt) - new Date(a.takenAt)
    )
  }, [photos])

  const groupedPhotos = useMemo(() => {
    const groups = {}

    sortedPhotos.forEach((photo) => {
      const date = new Date(photo.takenAt)

      const key = `${date.getFullYear()}-${date.getMonth()}`

      if (!groups[key]) {
        groups[key] = {
          title: date.toLocaleDateString('en-US', {
            year: 'numeric',
            month: 'long'
          }),
          photos: []
        }
      }

      groups[key].photos.push(photo)
    })

    return Object.values(groups)
  }, [sortedPhotos])

  function toggleSelectionMode() {
    setSelectionMode((current) => !current)
    setSelectedPhotos([])
    setError(null)
  }

  function handlePhotoClick(photo) {
    if (selectionMode) {
      setSelectedPhotos((current) =>
        current.includes(photo.id)
          ? current.filter((id) => id !== photo.id)
          : [...current, photo.id]
      )

      return
    }

    const index = sortedPhotos.findIndex(
      (item) => item.id === photo.id
    )

    if (index !== -1) {
      setViewerIndex(index)
    }
  }

  function selectAll() {
    setSelectedPhotos(
      sortedPhotos.map((photo) => photo.id)
    )
  }

  async function handleDownload() {
    if (!selectedPhotos.length || downloading) {
      return
    }

    try {
      setDownloading(true)
      setError(null)

      const selected = sortedPhotos.filter((photo) =>
        selectedPhotos.includes(photo.id)
      )

      await downloadPhotos(selected)

      setSelectionMode(false)
      setSelectedPhotos([])
    } catch (err) {
      setError(err.message || 'Download failed.')
    } finally {
      setDownloading(false)
    }
  }

  async function handleUpload(files) {
    const uploadedPhotos = files.map((file) => {
      const url = URL.createObjectURL(file)

      localPhotoUrls.current.add(url)

      return {
        id: crypto.randomUUID(),
        fileName: file.name,
        takenAt: new Date(
          file.lastModified || Date.now()
        ).toISOString(),
        thumbnailUrl: url,
        originalUrl: url
      }
    })

    setPhotos((current) => [
      ...uploadedPhotos,
      ...current
    ])
  }

  const closeViewer = useCallback(() => {
    setViewerIndex(null)
  }, [])

  return (
    <div className="photo-library">
      <div className="photo-library-toolbar">
        <div>
          <h1>Library</h1>

          <p>
            {selectionMode
              ? `${selectedPhotos.length} selected`
              : `${photos.length} photos`}
          </p>
        </div>

        <div className="photo-library-actions">
          {selectionMode ? (
            <>
              <button
                type="button"
                onClick={selectAll}
                disabled={downloading}
              >
                Select all
              </button>

              <button
                type="button"
                onClick={toggleSelectionMode}
                disabled={downloading}
              >
                Cancel
              </button>
            </>
          ) : (
            <>
              <button
                type="button"
                onClick={toggleSelectionMode}
                disabled={!photos.length}
              >
                Select
              </button>

              <button
                type="button"
                className="photo-upload-button"
                onClick={() => setShowUpload(true)}
              >
                <Upload size={19} />
                <span>Upload</span>
              </button>
            </>
          )}
        </div>
      </div>

      {error && (
        <div className="photo-library-error">
          {error}
        </div>
      )}

      {photos.length === 0 && (
        <div className="photo-library-empty">
          <ImageOff size={48} />
          <h2>No photos found</h2>
          <p>Your photo library is empty.</p>
        </div>
      )}

      {groupedPhotos.map((group) => (
        <section
          className="photo-group"
          key={group.title}
        >
          <h2>{group.title}</h2>

          <div className="photo-grid">
            {group.photos.map((photo) => {
              const isSelected = selectedPhotos.includes(
                photo.id
              )

              return (
                <button
                  type="button"
                  key={photo.id}
                  className={`photo-thumbnail ${
                    isSelected ? 'selected' : ''
                  }`}
                  onClick={() => handlePhotoClick(photo)}
                  disabled={downloading}
                  aria-label={photo.fileName}
                  aria-pressed={
                    selectionMode ? isSelected : undefined
                  }
                >
                  <img
                    src={photo.thumbnailUrl}
                    alt={photo.fileName}
                    loading="lazy"
                    decoding="async"
                    draggable={false}
                  />

                  {selectionMode && (
                    <span className="photo-selection-indicator">
                      {isSelected ? '✓' : ''}
                    </span>
                  )}
                </button>
              )
            })}
          </div>
        </section>
      ))}

      {selectionMode && (
        <div className="photo-selection-toolbar">
          <span>
            {selectedPhotos.length} photos selected
          </span>

          <button
            type="button"
            onClick={handleDownload}
            disabled={!selectedPhotos.length || downloading}
          >
            <Download size={20} />

            {downloading
              ? 'Preparing download...'
              : `Download (${selectedPhotos.length})`}
          </button>
        </div>
      )}

      {viewerIndex !== null && (
        <PhotoViewer
          photos={sortedPhotos}
          initialIndex={viewerIndex}
          onClose={closeViewer}
        />
      )}

      {showUpload && (
        <PhotoUpload
          onClose={() => setShowUpload(false)}
          onUpload={handleUpload}
        />
      )}
    </div>
  )
}

export default PhotoLibraryPage