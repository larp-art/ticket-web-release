import { useState, useMemo } from 'react'
import { useParams, Link } from 'react-router-dom'
import { useQuery } from '@tanstack/react-query'
import { useTranslation } from 'react-i18next'
import { apiClient } from '../../api/client'
import { pdf } from '@react-pdf/renderer'
import { parseRoom, cabinKey } from '../../utils/roomUtils'
import { RoomSheetDocument } from './pdf/RoomSheetDocument'
import { ListDocument } from './pdf/ListDocument'
import type { Registration } from './pdf/types'
import { uiLocale } from '../../utils/format'

interface EventData {
  title: string
  slug: string
  categories: Record<string, string>
  registrations: Registration[]
  areaByRoom?: Record<string, string>
}

const ACTIVE = new Set(['Pending', 'Confirmed', 'Waitlisted', 'Paid', 'PartialPayment'])

// ── Haupt-Komponente ───────────────────────────────────────────────────────

type Tab = 'rooms' | 'list'

const uiCard = { background: 'var(--at-surface)', border: '1px solid var(--at-border)', borderRadius: 8, padding: '1rem' } as const
const uiMuted = { color: 'var(--at-muted)' } as const

export default function DruckereiPage() {
  const { t } = useTranslation()
  const { slug } = useParams<{ slug: string }>()
  const [tab, setTab] = useState<Tab>('rooms')
  const [selectedRooms, setSelectedRooms] = useState<Set<string>>(new Set())
  const [selectedCategories, setSelectedCategories] = useState<Set<string>>(new Set())
  const [selectedCharTypes, setSelectedCharTypes] = useState<Set<string>>(new Set())
  const [generating, setGenerating] = useState(false)

  const { data, isLoading } = useQuery<EventData>({
    queryKey: ['event-tickets', slug],
    queryFn: () => apiClient.get<EventData>(`/events/${slug}/registrations`).then(r => r.data),
  })

  const active = useMemo(
    () => (data?.registrations ?? []).filter(r => !r.isDeleted && ACTIVE.has(r.status)),
    [data]
  )

  const byRoom = useMemo(() => {
    const map: Record<string, Registration[]> = {}
    for (const r of active) {
      if (!r.assignedRoom) continue
      const key = cabinKey(r.assignedRoom)
      if (!map[key]) map[key] = []
      map[key].push(r)
    }
    return map
  }, [active])

  const areaGroups = useMemo(() => {
    const groups: Record<string, string[]> = {}
    for (const room of Object.keys(byRoom).sort((a, b) => a.localeCompare(b, uiLocale()))) {
      const [parsedArea] = parseRoom(room)
      const key = parsedArea ?? data?.areaByRoom?.[room] ?? '—'
      if (!groups[key]) groups[key] = []
      groups[key].push(room)
    }
    return groups
  }, [byRoom, data?.areaByRoom])

  const allRooms = Object.keys(byRoom).sort((a, b) => a.localeCompare(b, uiLocale()))

  function toggleRoom(room: string) {
    setSelectedRooms(prev => { const n = new Set(prev); n.has(room) ? n.delete(room) : n.add(room); return n })
  }
  function toggleArea(areaRooms: string[]) {
    const allSelected = areaRooms.every(r => selectedRooms.has(r))
    setSelectedRooms(prev => {
      const n = new Set(prev)
      for (const r of areaRooms) allSelected ? n.delete(r) : n.add(r)
      return n
    })
  }
  function selectAll() { setSelectedRooms(new Set(allRooms)) }
  function selectNone() { setSelectedRooms(new Set()) }

  const allCategories = useMemo(() => Object.entries(data?.categories ?? {}), [data])
  const allCharTypes = useMemo(() => {
    const types = new Set(active.map(r => r.characterType).filter(Boolean) as string[])
    return [...types].sort((a, b) => a.localeCompare(b, uiLocale()))
  }, [active])

  function toggleCat(id: string) {
    setSelectedCategories(prev => { const n = new Set(prev); n.has(id) ? n.delete(id) : n.add(id); return n })
  }
  function toggleCharType(ct: string) {
    setSelectedCharTypes(prev => { const n = new Set(prev); n.has(ct) ? n.delete(ct) : n.add(ct); return n })
  }

  const listFiltered = useMemo(() => active.filter(r => {
    if (selectedCategories.size > 0 && !selectedCategories.has(r.participantCategoryId)) return false
    if (selectedCharTypes.size > 0 && !selectedCharTypes.has(r.characterType ?? '')) return false
    return true
  }).sort((a, b) => `${a.lastName}${a.firstName}`.localeCompare(`${b.lastName}${b.firstName}`, uiLocale())),
    [active, selectedCategories, selectedCharTypes])

  const roomsToPrint = allRooms.filter(r => selectedRooms.has(r))

  const listTitle = [
    selectedCategories.size > 0 ? [...selectedCategories].map(id => data?.categories[id] ?? id).join(', ') : null,
    selectedCharTypes.size > 0 ? [...selectedCharTypes].join(', ') : null,
  ].filter(Boolean).join(' · ') || t('admin.druckerei.all')

  async function downloadRoomsPdf(rooms: string[]) {
    if (!data || rooms.length === 0) return
    setGenerating(true)
    try {
      const roomData = rooms.map(name => {
        const people = (byRoom[name] ?? []).slice().sort((a, b) =>
          `${a.lastName}${a.firstName}`.localeCompare(`${b.lastName}${b.firstName}`, uiLocale())
        )
        // Extract capacity from "(N/M)" suffix in any person's original room assignment
        let capacity: number | null = null
        for (const p of people) {
          const m = p.assignedRoom?.match(/\((\d+)\/(\d+)\)$/)
          if (m) { capacity = parseInt(m[2]); break }
        }
        const [parsedArea, roomShort] = parseRoom(name)
        const area = parsedArea ?? data.areaByRoom?.[name] ?? null
        return { name: roomShort, area, people, capacity }
      }).sort((a, b) => {
        const areaA = a.area ?? '￿'
        const areaB = b.area ?? '￿'
        const areaCmp = areaA.localeCompare(areaB, uiLocale())
        return areaCmp !== 0 ? areaCmp : a.name.localeCompare(b.name, uiLocale())
      })
      const blob = await pdf(
        <RoomSheetDocument eventTitle={data.title} rooms={roomData} categories={data.categories} t={t} />
      ).toBlob()
      const url = URL.createObjectURL(blob)
      const a = document.createElement('a')
      a.href = url
      a.download = t('admin.druckerei.fileRooms', { slug, pages: rooms.length })
      a.click()
      URL.revokeObjectURL(url)
    } finally {
      setGenerating(false)
    }
  }

  async function downloadListPdf() {
    if (!data) return
    setGenerating(true)
    try {
      const blob = await pdf(
        <ListDocument eventTitle={data.title} listTitle={listTitle} people={listFiltered} categories={data.categories} t={t} />
      ).toBlob()
      const url = URL.createObjectURL(blob)
      const a = document.createElement('a')
      a.href = url
      a.download = t('admin.druckerei.fileList', { slug })
      a.click()
      URL.revokeObjectURL(url)
    } finally {
      setGenerating(false)
    }
  }

  if (isLoading) return <div className="p-8" style={uiMuted}>{t('admin.common.loading')}</div>
  if (!data) return <div className="p-8" style={uiMuted}>{t('admin.druckerei.notFound')}</div>

  const tabBtn = (tb: Tab, label: string) => (
    <button onClick={() => setTab(tb)}
      className="px-5 py-2 text-[0.88rem] font-medium cursor-pointer border-0"
      style={{ background: tab === tb ? 'var(--at-accent)' : 'var(--at-surface)', color: tab === tb ? '#fff' : 'var(--at-muted)', borderRadius: 6 }}>
      {label}
    </button>
  )

  const pdfBtn = (label: string, onClick: () => void, disabled?: boolean) => (
    <button onClick={onClick} disabled={disabled || generating}
      className="px-4 py-1.5 max-md:py-2.5 rounded font-semibold text-[0.88rem] cursor-pointer border-0 disabled:opacity-40"
      style={{ background: '#c8282d', color: '#fff' }}>
      {generating ? t('admin.druckerei.generatingPdf') : label}
    </button>
  )

  return (
    <div className="p-4 sm:p-8 w-full max-w-[1100px] mx-auto">
      <div className="flex flex-wrap items-center gap-x-3 gap-y-2 mb-6">
        <Link to="/admin/druckvorlagen" style={{ padding: '6px 16px', background: 'var(--ac-232323,#232323)', border: '1px solid var(--ac-444444,#444444)', borderRadius: 7, color: 'var(--acf-e0e0e0,#e0e0e0)', textDecoration: 'none', fontSize: 13, fontWeight: 500 }}>← {t('admin.druckerei.backToTemplates')}</Link>
        <div className="max-md:hidden" style={{ width: 2, height: 24, background: 'var(--ac-555555,#555555)', borderRadius: 1, flexShrink: 0 }} />
        {/* Handy: Überschrift samt Veranstaltung in eigener Zeile unter dem Zurück-Knopf */}
        <div className="flex flex-wrap items-baseline gap-x-3 gap-y-1 max-md:w-full">
          <h1 className="text-[1.3rem] font-bold">{t('admin.druckvorlagen.title')}</h1>
          <span className="text-[0.85rem]" style={uiMuted}>— {data.title}</span>
        </div>
      </div>

      <div className="flex flex-wrap gap-2 mb-6">
        {tabBtn('rooms', `🏠 ${t('admin.druckerei.tabRooms')}`)}
        {tabBtn('list', `📋 ${t('admin.druckerei.tabList')}`)}
      </div>

      {/* ── Zimmer-Tab ─────────────────────────────────────────────── */}
      {tab === 'rooms' && (
        <div className="flex flex-col gap-4">
          {allRooms.length === 0 && <p style={uiMuted}>{t('admin.druckerei.noRoomAssignments')}</p>}

          {allRooms.length > 0 && (
            <>
              <div className="flex flex-wrap items-center gap-3">
                <span style={uiMuted} className="text-[0.85rem]">
                  {t('admin.druckerei.roomsSelected', { count: selectedRooms.size, total: allRooms.length })}
                </span>
                <button onClick={selectAll} className="text-[0.8rem] cursor-pointer border-0 bg-transparent max-md:py-2"
                  style={{ color: 'var(--at-accent)' }}>{t('admin.druckerei.all')}</button>
                <button onClick={selectNone} className="text-[0.8rem] cursor-pointer border-0 bg-transparent max-md:py-2"
                  style={uiMuted}>{t('admin.druckerei.none')}</button>
                {pdfBtn(t('admin.druckerei.pagesAsPdf', { count: selectedRooms.size }), () => downloadRoomsPdf(roomsToPrint), selectedRooms.size === 0)}
              </div>

              {Object.entries(areaGroups).map(([area, rooms]) => (
                <div key={area} style={uiCard}>
                  <div className="flex flex-wrap items-center gap-2 mb-3">
                    <input type="checkbox"
                      checked={rooms.every(r => selectedRooms.has(r))}
                      ref={el => { if (el) el.indeterminate = rooms.some(r => selectedRooms.has(r)) && !rooms.every(r => selectedRooms.has(r)) }}
                      onChange={() => toggleArea(rooms)}
                      className="cursor-pointer" />
                    <span className="font-semibold text-[0.9rem]">
                      {area === '—' ? t('admin.druckerei.noArea') : area}
                    </span>
                    <span className="text-[0.78rem]" style={uiMuted}>
                      {t('admin.druckerei.roomCount', { count: rooms.length })} · {t('admin.druckerei.personCount', { count: rooms.reduce((s, r) => s + (byRoom[r]?.length ?? 0), 0) })}
                    </span>
                    <button
                      onClick={() => downloadRoomsPdf(rooms)}
                      disabled={generating}
                      className="ml-auto px-3 py-0.5 max-md:py-2 rounded text-[0.78rem] cursor-pointer border-0 disabled:opacity-40"
                      style={{ background: '#c8282d', color: '#fff' }}>
                      {generating ? '…' : `⬇ ${t('admin.druckerei.pdfShort')}`}
                    </button>
                  </div>

                  <div className="flex flex-col gap-1 pl-5 max-md:pl-1">
                    {rooms.map(room => {
                      const [, roomShort] = parseRoom(room)
                      const count = byRoom[room]?.length ?? 0
                      return (
                        <label key={room} className="flex items-center gap-2 cursor-pointer py-0.5 max-md:py-1.5">
                          <input type="checkbox"
                            checked={selectedRooms.has(room)}
                            onChange={() => toggleRoom(room)}
                            className="cursor-pointer" />
                          <span className="text-[0.88rem]">{roomShort}</span>
                          <span className="text-[0.78rem]" style={uiMuted}>{t('admin.druckerei.personCount', { count })}</span>
                        </label>
                      )
                    })}
                  </div>
                </div>
              ))}
            </>
          )}
        </div>
      )}

      {/* ── Listen-Tab ─────────────────────────────────────────────── */}
      {tab === 'list' && (
        <div className="flex flex-col gap-4">
          <div className="grid gap-4 grid-cols-1 md:grid-cols-2">
            <div style={uiCard}>
              <p className="text-[0.78rem] uppercase tracking-wider mb-3 font-semibold" style={uiMuted}>{t('admin.druckerei.ticketType')}</p>
              <div className="flex flex-col gap-1.5">
                {allCategories.map(([id, name]) => {
                  const count = active.filter(r => r.participantCategoryId === id).length
                  return (
                    <label key={id} className="flex items-center gap-2 cursor-pointer max-md:py-1">
                      <input type="checkbox" checked={selectedCategories.has(id)} onChange={() => toggleCat(id)} />
                      <span className="text-[0.88rem]">{name}</span>
                      <span className="text-[0.78rem]" style={uiMuted}>{count}</span>
                    </label>
                  )
                })}
              </div>
            </div>

            <div style={uiCard}>
              <p className="text-[0.78rem] uppercase tracking-wider mb-3 font-semibold" style={uiMuted}>{t('admin.druckerei.characterType')}</p>
              {allCharTypes.length === 0
                ? <p className="text-[0.85rem]" style={uiMuted}>{t('admin.druckerei.noCharacterTypes')}</p>
                : (
                  <div className="flex flex-col gap-1.5">
                    {allCharTypes.map(ct => {
                      const count = active.filter(r => r.characterType === ct).length
                      return (
                        <label key={ct} className="flex items-center gap-2 cursor-pointer max-md:py-1">
                          <input type="checkbox" checked={selectedCharTypes.has(ct)} onChange={() => toggleCharType(ct)} />
                          <span className="text-[0.88rem]">{ct}</span>
                          <span className="text-[0.78rem]" style={uiMuted}>{count}</span>
                        </label>
                      )
                    })}
                  </div>
                )}
            </div>
          </div>

          <div className="flex flex-wrap items-center gap-3">
            <span style={uiMuted} className="text-[0.85rem]">
              {t('admin.druckerei.peopleInList', { count: listFiltered.length })}
              {selectedCategories.size === 0 && selectedCharTypes.size === 0 && ` ${t('admin.druckerei.noFiltersActive')}`}
            </span>
            {pdfBtn(t('admin.druckerei.listAsPdf'), downloadListPdf)}
          </div>
        </div>
      )}
    </div>
  )
}
