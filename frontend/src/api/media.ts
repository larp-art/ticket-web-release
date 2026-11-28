import { apiClient } from './client'

export interface MediaFile {
  fileName: string
  url: string
  displayName: string
  isPublic: boolean
  size: number
  isImage: boolean
  uploadedAt: string
}

export const mediaApi = {
  list: () => apiClient.get<MediaFile[]>('/media').then(r => r.data),
  upload: (file: File) => {
    const form = new FormData()
    form.append('file', file)
    return apiClient.post<MediaFile>('/media', form, {
      headers: { 'Content-Type': 'multipart/form-data' },
    }).then(r => r.data)
  },
  rename: (fileName: string, displayName: string) =>
    apiClient.patch(`/media/${fileName}/display-name`, { displayName }),
  setVisibility: (fileName: string, isPublic: boolean) =>
    apiClient.patch(`/media/${fileName}/visibility`, { isPublic }),
  delete: (fileName: string) => apiClient.delete(`/media/${fileName}`),
}
