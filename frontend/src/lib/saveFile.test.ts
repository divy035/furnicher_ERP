import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { saveFile } from './saveFile'

describe('saveFile', () => {
  const createObjectURL = vi.fn(() => 'blob:abc')
  const revokeObjectURL = vi.fn()
  let clicked: Array<{ href: string; download: string; inPage: boolean }>

  beforeEach(() => {
    clicked = []
    vi.useFakeTimers()
    Object.defineProperty(URL, 'createObjectURL', { value: createObjectURL, configurable: true, writable: true })
    Object.defineProperty(URL, 'revokeObjectURL', { value: revokeObjectURL, configurable: true, writable: true })
    vi.spyOn(HTMLAnchorElement.prototype, 'click').mockImplementation(function (this: HTMLAnchorElement) {
      clicked.push({ href: this.href, download: this.download, inPage: document.body.contains(this) })
    })
  })

  afterEach(() => {
    vi.useRealTimers()
    vi.restoreAllMocks()
    createObjectURL.mockClear()
    revokeObjectURL.mockClear()
    Reflect.deleteProperty(URL, 'createObjectURL')
    Reflect.deleteProperty(URL, 'revokeObjectURL')
  })

  it('clicks a temporary download link with the file name, then removes the link', () => {
    const blob = new Blob(['a,b'], { type: 'text/csv' })

    saveFile({ blob, fileName: 'sales.csv' })

    expect(createObjectURL).toHaveBeenCalledWith(blob)
    expect(clicked).toEqual([{ href: 'blob:abc', download: 'sales.csv', inPage: true }])
    expect(document.querySelector('a[download]')).toBeNull()
  })

  it('releases the temporary address a little later, not before the browser has started the save', () => {
    saveFile({ blob: new Blob(['x']), fileName: 'x.csv' })

    expect(revokeObjectURL).not.toHaveBeenCalled()
    vi.advanceTimersByTime(30_000)
    expect(revokeObjectURL).toHaveBeenCalledWith('blob:abc')
  })
})
