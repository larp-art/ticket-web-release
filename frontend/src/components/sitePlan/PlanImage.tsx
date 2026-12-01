import { stretchOf } from '../../utils/sitePlan/size'
import type { SitePlanDoc } from '../../utils/sitePlan/types'

/** Hintergrundbild eines Plans: unverzerrt eingepasst, danach wie der Plan in der Höhe gestreckt */
export function PlanImage({ doc, href }: { doc: SitePlanDoc; href: string }) {
  const stretch = stretchOf(doc)
  return (
    <image href={href} width={doc.width} height={doc.height / stretch} transform={stretch === 1 ? undefined : `scale(1 ${stretch})`}
      opacity={doc.imageOpacity} preserveAspectRatio="xMidYMid meet" style={{ pointerEvents: 'none' }} />
  )
}
