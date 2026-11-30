import { useEffect, useState } from 'react'
import { getPhotoThumbnail, getPhotoPreview, getPhotoOriginal } from '../api/photoApi'

const imageLoaders = {
    thumbnail: getPhotoThumbnail,
    preview: getPhotoPreview,
    original: getPhotoOriginal
}

export default function useAuthenticatedImage(id, type = 'thumbnail', enabled = true) {
    const [image, setImage] = useState(null)
    const [loading, setLoading] = useState(false)
    const [error, setError] = useState(null)

    useEffect(() => {
        setImage(null)
        setError(null)
        setLoading(false)

        if (!id || !enabled) {
            return
        }

        const controller = new AbortController()
        let objectUrl = null

        const loadImage = async () => {
            setLoading(true)

            try {
                const loader = imageLoaders[type]

                if (!loader) {
                    throw new Error('Invalid image type')
                }

                const blob = await loader(id, controller.signal)

                if (controller.signal.aborted) {
                    return
                }

                objectUrl = URL.createObjectURL(blob)
                setImage({ id, type, url: objectUrl })
            } catch (err) {
                if (!controller.signal.aborted) {
                    setError(err)
                }
            } finally {
                if (!controller.signal.aborted) {
                    setLoading(false)
                }
            }
        }

        loadImage()

        return () => {
            controller.abort()

            if (objectUrl) {
                URL.revokeObjectURL(objectUrl)
            }
        }
    }, [id, type, enabled])

    const imageUrl = enabled && image?.id === id && image?.type === type ? image.url : null

    return { imageUrl, loading, error }
}