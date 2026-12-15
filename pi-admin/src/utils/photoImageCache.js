import { getPhotoThumbnail } from '../api/photoApi'
import { getToken } from './authStorage'

const MAX_CACHE_BYTES = 64 * 1024 * 1024
const MAX_CACHE_ITEMS = 1024
const MAX_CONCURRENT_REQUESTS = 6

const cache = new Map()
const pending = new Map()

let queue = []
let cacheBytes = 0
let activeRequests = 0
let sessionToken = getToken()

function abortError() {
    return new DOMException('Request aborted', 'AbortError')
}

function getCached(id) {
    const blob = cache.get(id)

    if (!blob) return null

    // Move recently used item to the end.
    cache.delete(id)
    cache.set(id, blob)

    return blob
}

function storeCached(id, blob) {
    if (blob.size > MAX_CACHE_BYTES) return

    const previous = cache.get(id)

    if (previous) {
        cacheBytes -= previous.size
        cache.delete(id)
    }

    cache.set(id, blob)
    cacheBytes += blob.size

    while (
        cacheBytes > MAX_CACHE_BYTES ||
        cache.size > MAX_CACHE_ITEMS
    ) {
        const oldestId = cache.keys().next().value
        const oldestBlob = cache.get(oldestId)

        cacheBytes -= oldestBlob.size
        cache.delete(oldestId)
    }
}

function finishJob(job, error, blob = null) {
    if (pending.get(job.id) === job) {
        pending.delete(job.id)
    }

    for (const waiter of job.waiters) {
        waiter.cleanup()

        if (error) {
            waiter.reject(error)
        } else {
            waiter.resolve(blob)
        }
    }

    job.waiters.clear()
}

function processQueue() {
    while (
        activeRequests < MAX_CONCURRENT_REQUESTS &&
        queue.length > 0
    ) {
        const job = queue.shift()

        if (
            pending.get(job.id) !== job ||
            job.waiters.size === 0 ||
            job.controller.signal.aborted
        ) {
            continue
        }

        activeRequests++

        Promise.resolve()
            .then(() =>
                getPhotoThumbnail(job.id, job.controller.signal)
            )
            .then(blob => {
                if (
                    job.controller.signal.aborted ||
                    pending.get(job.id) !== job ||
                    job.token !== getToken()
                ) {
                    throw abortError()
                }

                storeCached(job.id, blob)

                finishJob(job, null, blob)
            })
            .catch(error => {
                finishJob(job, error)
            })
            .finally(() => {
                activeRequests--
                processQueue()
            })
    }
}

export function clearThumbnailCache() {
    cache.clear()
    cacheBytes = 0

    for (const job of pending.values()) {
        job.controller.abort()
        finishJob(job, abortError())
    }

    pending.clear()
    queue = []
}

function synchronizeSession() {
    const token = getToken()

    if (token !== sessionToken) {
        clearThumbnailCache()
        sessionToken = token
    }

    return token
}

export function getCachedThumbnail(id, signal) {
    const token = synchronizeSession()

    if (!token) {
        return Promise.reject(new Error('Not authenticated'))
    }

    if (signal?.aborted) {
        return Promise.reject(abortError())
    }

    const cached = getCached(id)

    if (cached) {
        return Promise.resolve(cached)
    }

    let job = pending.get(id)

    if (!job) {
        job = {
            id,
            token,
            controller: new AbortController(),
            waiters: new Set()
        }

        pending.set(id, job)
        queue.push(job)
    }

    return new Promise((resolve, reject) => {
        const waiter = {
            resolve,
            reject,
            cleanup: () => {
                signal?.removeEventListener('abort', onAbort)
            }
        }

        function onAbort() {
            waiter.cleanup()
            job.waiters.delete(waiter)

            reject(abortError())

            if (job.waiters.size === 0) {
                if (pending.get(id) === job) {
                    pending.delete(id)
                }

                queue = queue.filter(item => item !== job)

                job.controller.abort()
            }
        }

        job.waiters.add(waiter)

        signal?.addEventListener('abort', onAbort, {
            once: true
        })

        processQueue()
    })
}

export function getThumbnailCacheStats() {
    return {
        cachedImages: cache.size,
        cacheBytes,
        cacheMB: Number(
            (cacheBytes / 1024 / 1024).toFixed(2)
        ),
        activeRequests,
        pendingRequests: pending.size,
        queuedRequests: queue.length
    }
}

window.addEventListener('auth-changed', synchronizeSession)
window.addEventListener('storage', synchronizeSession)