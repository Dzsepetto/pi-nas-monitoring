import { useState, useEffect } from 'react'
import { Folder, ArrowLeft, ChevronRight, Images, LoaderCircle, FolderOpen } from 'lucide-react'
import { getPhotoFolders } from '../../api/photoApi'
import './style/photoFolderView.css'

function PhotoFolderView({ path, onPathChange, onOpenGallery }) {
    const [data, setData] = useState(null)
    const [loading, setLoading] = useState(true)
    const [error, setError] = useState(null)
    const [retry, setRetry] = useState(0)

    useEffect(() => {
        const controller = new AbortController()

        setLoading(true)
        setError(null)
        setData(null)

        getPhotoFolders(path, controller.signal)
            .then(result => {
                if (!controller.signal.aborted) {
                    setData(result)
                }
            })
            .catch(err => {
                if (!controller.signal.aborted) {
                    console.error('Failed to load folders:', err)
                    setError('Failed to load folders.')
                }
            })
            .finally(() => {
                if (!controller.signal.aborted) {
                    setLoading(false)
                }
            })

        return () => controller.abort()
    }, [path, retry])

    const segments = path ? path.split('/') : []

    const handleFolderClick = (folder) => {
        if (folder.hasSubfolders) {
            onPathChange(folder.relativePath)
        } else {
            onOpenGallery(folder.relativePath)
        }
    }

    const handleBack = () => {
        onPathChange(segments.slice(0, -1).join('/'))
    }

    return (
        <div className="photo-folder-view">
            <div className="photo-folder-heading">
                <h1>{segments.at(-1) || 'Folders'}</h1>
                {data && (
                    <p>{data.folders.length.toLocaleString('en-US')} folders</p>
                )}
            </div>

            <div className="photo-folder-navigation">
                {path && (
                    <button type="button" className="photo-folder-back" onClick={handleBack} aria-label="Go back">
                        <ArrowLeft size={20} />
                    </button>
                )}

                <div className="photo-folder-breadcrumb">
                    <button type="button" onClick={() => onPathChange('')}>
                        Library
                    </button>

                    {segments.map((segment, index) => (
                        <div className="photo-folder-breadcrumb-item" key={index}>
                            <ChevronRight size={15} />
                            <button type="button" onClick={() => onPathChange(segments.slice(0, index + 1).join('/'))}>
                                {segment}
                            </button>
                        </div>
                    ))}
                </div>
            </div>

            {loading && (
                <div className="photo-folder-status">
                    <LoaderCircle size={26} className="photo-folder-spinner" />
                    <span>Loading folders...</span>
                </div>
            )}

            {error && (
                <div className="photo-folder-status">
                    <p>{error}</p>
                    <button type="button" className="photo-folder-retry" onClick={() => setRetry(previous => previous + 1)}>
                        Try again
                    </button>
                </div>
            )}

            {!loading && !error && data && (
                <>
                    <div className="photo-folder-grid">
                        {data.directPhotoCount > 0 && (
                            <button type="button" className="photo-folder-card" onClick={() => onOpenGallery(path)}>
                                <Images size={52} className="photo-folder-images-icon" />
                                <span className="photo-folder-name">Photos</span>
                                <span className="photo-folder-count">
                                    {data.directPhotoCount.toLocaleString('en-US')} photos
                                </span>
                            </button>
                        )}

                        {data.folders.map(folder => (
                            <button type="button" className="photo-folder-card" key={folder.relativePath} onClick={() => handleFolderClick(folder)} title={folder.name}>
                                <Folder size={58} strokeWidth={1.4} className="photo-folder-icon" />
                                <span className="photo-folder-name">{folder.name}</span>
                                <span className="photo-folder-count">
                                    {folder.photoCount.toLocaleString('en-US')} photos
                                </span>
                            </button>
                        ))}
                    </div>

                    {data.folders.length === 0 && data.directPhotoCount === 0 && (
                        <div className="photo-folder-status">
                            <FolderOpen size={44} />
                            <h2>No folders</h2>
                            <span>This folder is empty.</span>
                        </div>
                    )}
                </>
            )}
        </div>
    )
}

export default PhotoFolderView