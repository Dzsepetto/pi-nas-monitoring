import JSZip from 'jszip'

function saveFile(blob, fileName) {
  const url = URL.createObjectURL(blob)
  const link = document.createElement('a')

  link.href = url
  link.download = fileName

  document.body.appendChild(link)
  link.click()
  link.remove()

  setTimeout(() => {
    URL.revokeObjectURL(url)
  }, 60000)
}

async function fetchPhoto(photo) {
  const response = await fetch(
    photo.originalUrl || photo.thumbnailUrl
  )

  if (!response.ok) {
    throw new Error(`Failed to download ${photo.fileName}`)
  }

  return await response.blob()
}

export async function downloadPhoto(photo) {
  const blob = await fetchPhoto(photo)

  saveFile(
    blob,
    photo.fileName || `photo-${photo.id}.jpg`
  )
}

export async function downloadPhotos(photos) {
  if (!photos.length) {
    return
  }

  if (photos.length === 1) {
    await downloadPhoto(photos[0])
    return
  }

  const zip = new JSZip()

  for (const photo of photos) {
    const blob = await fetchPhoto(photo)

    const originalName =
      photo.fileName || `photo-${photo.id}.jpg`

    let fileName = originalName
    let counter = 1

    while (zip.file(fileName)) {
      fileName = `${counter++}-${originalName}`
    }

    zip.file(fileName, blob)
  }

  const zipBlob = await zip.generateAsync({
    type: 'blob',
    compression: 'STORE'
  })

  const date = new Date().toISOString().slice(0, 10)

  saveFile(zipBlob, `pi-photos-${date}.zip`)
}