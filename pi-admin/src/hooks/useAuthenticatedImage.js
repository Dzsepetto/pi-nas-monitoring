import { useEffect, useState, useSyncExternalStore } from 'react'
import { getPhotoPreview, getPhotoOriginal } from '../api/photoApi'
import { getCachedThumbnail } from '../utils/photoImageCache'
import { getToken } from '../utils/authStorage'

const imageLoaders = {
    thumbnail: getCachedThumbnail,
    preview: getPhotoPreview,
    original: getPhotoOriginal
}

function subscribeToAuth(callback) {
    window.addEventListener('auth-changed', callback)
    window.addEventListener('storage', callback)

    return () => {
        window.removeEventListener('auth-changed', callback)
        window.removeEventListener('storage', callback)
    }
}

export default function useAuthenticatedImage(
    id,
    type = 'thumbnail',
    enabled = true
) {
    const token = useSyncExternalStore(
        subscribeToAuth,
        getToken
    )

    const [image, setImage] = useState(null)
    const [loading, setLoading] = useState(false)
    const [error, setError] = useState(null)

    useEffect(() => {
        setImage(null)
        setError(null)
        setLoading(false)

        if (!id || !enabled || !token) {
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

                const blob = await loader(
                    id,
                    controller.signal
                )

                if (controller.signal.aborted) {
                    return
                }

                objectUrl = URL.createObjectURL(blob)

                setImage({
                    id,
                    type,
                    token,
                    url: objectUrl
                })
            } catch (err) {
                if (
                    !controller.signal.aborted &&
                    err.name !== 'AbortError'
                ) {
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
    }, [id, type, enabled, token])

    const imageUrl =
        enabled &&
        token &&
        image?.id === id &&
        image?.type === type &&
        image?.token === token
            ? image.url
            : null

    return {
        imageUrl,
        loading,
        error
    }
}