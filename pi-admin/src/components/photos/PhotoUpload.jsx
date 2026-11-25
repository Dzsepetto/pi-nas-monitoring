import { useState, useRef, useEffect } from 'react'
import { createPortal } from 'react-dom'
import { X, Plus, Upload } from 'lucide-react'
import './style/photoUpload.css'

function PhotoUpload({ onClose, onUpload }) {
  const inputRef = useRef(null)
  const previewUrls = useRef(new Set())

  const [files, setFiles] = useState([])
  const [uploading, setUploading] = useState(false)
  const [error, setError] = useState(null)

  useEffect(() => {
    const previousOverflow = document.body.style.overflow
    document.body.style.overflow = 'hidden'

    return () => {
      document.body.style.overflow = previousOverflow

      previewUrls.current.forEach((url) => {
        URL.revokeObjectURL(url)
      })

      previewUrls.current.clear()
    }
  }, [])

  function handleFileChange(e) {
    const selectedFiles = Array.from(e.target.files || [])

    const validFiles = selectedFiles.filter(
      (file) =>
        file.type.startsWith('image/') ||
        /\.(jpg|jpeg|png|webp|gif|heic|heif)$/i.test(file.name)
    )

    if (validFiles.length !== selectedFiles.length) {
      setError('Some selected files are not supported.')
    } else {
      setError(null)
    }

    const newFiles = validFiles.map((file) => {
      const previewUrl = URL.createObjectURL(file)

      previewUrls.current.add(previewUrl)

      return {
        id: crypto.randomUUID(),
        file,
        previewUrl
      }
    })

    setFiles((current) => [...current, ...newFiles])

    e.target.value = ''
  }

  function removeFile(id) {
    const item = files.find((file) => file.id === id)

    if (item) {
      URL.revokeObjectURL(item.previewUrl)
      previewUrls.current.delete(item.previewUrl)
    }

    setFiles((current) =>
      current.filter((file) => file.id !== id)
    )
  }

  async function handleUpload() {
    if (!files.length || uploading) {
      return
    }

    try {
      setUploading(true)
      setError(null)

      await onUpload(files.map((item) => item.file))

      onClose()
    } catch (err) {
      setError(err.message || 'Upload failed.')
    } finally {
      setUploading(false)
    }
  }

  return createPortal(
    <div className="photo-upload-overlay">
      <section
        className="photo-upload-modal"
        role="dialog"
        aria-modal="true"
        aria-label="Upload photos"
      >
        <header className="photo-upload-header">
          <div>
            <h2>Upload photos</h2>
            <p>{files.length} photos selected</p>
          </div>

          <button
            type="button"
            className="photo-upload-close"
            onClick={onClose}
            disabled={uploading}
            aria-label="Close upload"
          >
            <X size={24} />
          </button>
        </header>

        <input
          ref={inputRef}
          type="file"
          accept="image/*,.heic,.heif"
          multiple
          hidden
          onChange={handleFileChange}
        />

        <div className="photo-upload-body">
          <div className="photo-upload-grid">
            {files.map((item) => (
              <div
                className="photo-upload-preview"
                key={item.id}
              >
                <img
                  src={item.previewUrl}
                  alt={item.file.name}
                />

                <button
                  type="button"
                  className="photo-upload-remove"
                  onClick={() => removeFile(item.id)}
                  disabled={uploading}
                  aria-label={`Remove ${item.file.name}`}
                >
                  <X size={16} />
                </button>
              </div>
            ))}

            <button
              type="button"
              className="photo-upload-add"
              onClick={() => inputRef.current?.click()}
              disabled={uploading}
            >
              <Plus size={28} />
              <span>Add photos</span>
            </button>
          </div>
        </div>

        {error && (
          <div className="photo-upload-error">
            {error}
          </div>
        )}

        <footer className="photo-upload-footer">
          <button
            type="button"
            className="photo-upload-submit"
            onClick={handleUpload}
            disabled={!files.length || uploading}
          >
            <Upload size={20} />

            {uploading
              ? 'Uploading...'
              : `Upload ${files.length} photos`}
          </button>
        </footer>
      </section>
    </div>,
    document.body
  )
}

export default PhotoUpload