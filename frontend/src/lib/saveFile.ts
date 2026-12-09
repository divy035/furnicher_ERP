import type { DownloadedFile } from '../api/apiClient'

/** Hands a downloaded file to the browser, which saves it in the Downloads folder (like clicking a download link). */
export function saveFile(file: DownloadedFile): void {
  const url = URL.createObjectURL(file.blob)
  const link = document.createElement('a')
  link.href = url
  link.download = file.fileName
  link.hidden = true
  document.body.append(link)
  link.click()
  link.remove()
  // Give the browser time to start the save before the temporary address is released.
  setTimeout(() => URL.revokeObjectURL(url), 30_000)
}
