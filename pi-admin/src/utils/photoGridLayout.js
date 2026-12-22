export function getPhotoGridGap(columns, mobile) {
    const maxGap = mobile ? 4 : 6

    const progress = Math.max(
        0,
        Math.min(1, (16 - columns) / (16 - 2))
    )

    return maxGap * progress
}