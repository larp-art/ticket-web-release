import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { apiClient } from '../api/client'

interface Event {
  id: string
  title: string
  slug: string
  description?: string
  startDate: string
  endDate: string
  hasTime: boolean
  isPublished: boolean
  locationId?: string
  registrationCount: number
}

export function useAdminEvents() {
  return useQuery<Event[]>({
    queryKey: ['admin-events'],
    queryFn: () => apiClient.get<Event[]>('/admin/events').then(r => r.data),
  })
}

export function useAdminEvent(id: string | undefined) {
  return useQuery({
    queryKey: ['admin-event', id],
    queryFn: () => apiClient.get(`/admin/events/${id}`).then(r => r.data),
    enabled: !!id,
  })
}

export function useUpdateAdminEvent(id: string) {
  const qc = useQueryClient()
  return useMutation({
    mutationFn: (data: unknown) => apiClient.put(`/admin/events/${id}`, data),
    onSuccess: () => {
      qc.invalidateQueries({ queryKey: ['admin-events'] })
      qc.invalidateQueries({ queryKey: ['admin-event', id] })
    },
  })
}
