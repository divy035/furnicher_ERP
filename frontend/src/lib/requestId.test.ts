import { afterEach, describe, expect, it, vi } from 'vitest'
import { isGuid, newRequestId } from './requestId'

afterEach(() => {
  vi.unstubAllGlobals()
})

describe('newRequestId', () => {
  it('gives a valid GUID every time, and never the same one twice', () => {
    const ids = new Set(Array.from({ length: 50 }, () => newRequestId()))

    expect(ids.size).toBe(50)
    for (const id of ids) {
      expect(isGuid(id)).toBe(true)
    }
  })

  it('still builds a valid version-4 GUID when crypto.randomUUID is missing (old browsers)', () => {
    vi.stubGlobal('crypto', { getRandomValues: (bytes: Uint8Array) => bytes.fill(255) })

    const id = newRequestId()

    expect(isGuid(id)).toBe(true)
    expect(id[14]).toBe('4') // version 4
    expect('89ab').toContain(id[19] ?? '') // RFC 4122 variant
  })
})

describe('isGuid', () => {
  it('accepts GUIDs in either letter case', () => {
    expect(isGuid('6f1f0c52-3c29-4f0e-9d3a-0d6f8d7f1111')).toBe(true)
    expect(isGuid('6F1F0C52-3C29-4F0E-9D3A-0D6F8D7F1111')).toBe(true)
  })

  it.each([undefined, '', 'new', '123', '6f1f0c52-3c29-4f0e-9d3a-0d6f8d7f111', '6f1f0c52-3c29-4f0e-9d3a-0d6f8d7f11111', '6f1f0c52_3c29_4f0e_9d3a_0d6f8d7f1111', '../6f1f0c52-3c29-4f0e-9d3a-0d6f8d7f1111', '6f1f0c52-3c29-4f0e-9d3a-0d6f8d7f111g'])(
    'rejects %s',
    (value) => {
      expect(isGuid(value)).toBe(false)
    },
  )
})
