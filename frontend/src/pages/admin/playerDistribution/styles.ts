import type { CSSProperties } from 'react'

// Knöpfe im Kopf und in den Ansichten

export const btnBase: CSSProperties = { padding: '6px 16px', background: 'var(--ac-overlay)', border: '1px solid var(--ac-line-strong)', borderRadius: 7, cursor: 'pointer', fontSize: 13, fontWeight: 500, fontFamily: 'inherit', color: 'var(--ac-fg-strong)' }

export const toggleBtn = (active: boolean): CSSProperties => ({
  ...btnBase,
  background: active ? 'var(--ac-info-line)' : 'var(--ac-overlay)',
  color: active ? 'var(--ac-fg-info)' : 'var(--ac-fg-strong)',
  borderColor: active ? 'var(--ac-info-strong)' : 'var(--ac-line-strong)',
})

/** Blauer Hauptknopf (Handy-Leisten) */
export const primaryBtn: CSSProperties = { ...btnBase, background: '#4466ff', borderColor: '#4466ff', color: '#fff' }
