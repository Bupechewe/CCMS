import { describe, expect, it, vi } from 'vitest'
import { apiClient } from './client'
import { getPublicCategories, getPublicDepartments } from './public-complaints'

describe('public submission lists', () => {
  it.each([getPublicCategories, getPublicDepartments])('loads every page beyond the first', async (load) => {
    const all = Array.from({ length: 230 }, (_, id) => ({ id, name: `Item ${id}`, code: `I${id}`, description: null }))
    const get = vi.spyOn(apiClient, 'get').mockImplementation((_path, config) => {
      const { page, pageSize } = config!.params as { page: number; pageSize: number }
      return Promise.resolve({
        data: { page, pageSize, totalCount: all.length, items: all.slice((page - 1) * pageSize, page * pageSize) },
      })
    })

    expect((await load('campus')).items).toHaveLength(230)
    expect(get).toHaveBeenCalledTimes(3)
    get.mockRestore()
  })
})
