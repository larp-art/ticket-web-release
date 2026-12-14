import { Component, Suspense, type ReactNode } from 'react'
import { useTranslation } from 'react-i18next'
import { LazyLoadError } from '../../utils/lazyPage'

type Props = { fallback: ReactNode; failed: ReactNode; resetKey: string; children: ReactNode }

// Fängt nur den Ladefehler eines nachgeladenen Bereichs (LazyLoadError). Jeder andere Fehler läuft weiter wie ohne diese Hülle.
class Catch extends Component<Props, { error: unknown }> {
  state: { error: unknown } = { error: null }

  static getDerivedStateFromError(error: unknown) {
    return { error }
  }

  // Andere Adresse: neuer Versuch, die Seite dort kann längst geladen sein.
  componentDidUpdate(previous: Props) {
    if (this.state.error && previous.resetKey !== this.props.resetKey) this.setState({ error: null })
  }

  render() {
    const { error } = this.state
    if (error instanceof LazyLoadError) return this.props.failed
    if (error) throw error
    return <Suspense fallback={this.props.fallback}>{this.props.children}</Suspense>
  }
}

/** Hülle um nachgeladene Seiten (lazyPage): zeigt `fallback` während des Ladens und einen Hinweis mit „Neu laden“, wenn die
 *  Datei nicht geholt werden konnte, statt einer leeren Seite. `resetKey` ist die Adresse der Seite. */
export default function LazyBoundary({ fallback, resetKey, children }: { fallback: ReactNode; resetKey: string; children: ReactNode }) {
  const { t } = useTranslation()
  const failed = (
    <div role="alert" className="p-8 flex flex-col items-start gap-3">
      <p className="m-0">{t('common.pageLoadFailed')}</p>
      <button type="button" onClick={() => window.location.reload()}
        className="px-4 py-2 rounded-[6px] border border-current bg-transparent text-inherit text-[0.9rem] font-semibold cursor-pointer">
        {t('common.reload')}
      </button>
    </div>
  )
  return <Catch fallback={fallback} failed={failed} resetKey={resetKey}>{children}</Catch>
}
