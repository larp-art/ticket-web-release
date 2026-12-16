// ESLint für die Oberfläche: Hook-Regeln (Abhängigkeiten von useEffect/useMemo/useCallback), kein `any`, keine Browser-Dialoge.
// Aufruf: npm run lint (prüft zusätzlich, dass keine festen Farben statt Rollen im Code stehen).
import tseslint from 'typescript-eslint'
import reactHooks from 'eslint-plugin-react-hooks'

export default tseslint.config(
  { ignores: ['dist/**', 'node_modules/**'] },
  {
    files: ['src/**/*.{ts,tsx}'],
    languageOptions: { parser: tseslint.parser },
    plugins: { 'react-hooks': reactHooks, '@typescript-eslint': tseslint.plugin },
    linterOptions: { reportUnusedDisableDirectives: 'error' },
    rules: {
      'react-hooks/rules-of-hooks': 'error',
      'react-hooks/exhaustive-deps': 'error',
      '@typescript-eslint/no-explicit-any': 'error',
      // Rückfragen und Hinweise über useDialogs() (components/ui/DialogProvider), nicht über die Browser-Fenster
      'no-restricted-globals': ['error', { name: 'alert', message: 'useDialogs().alert verwenden' }, { name: 'confirm', message: 'useDialogs().confirm verwenden' }],
      'no-restricted-properties': ['error', { object: 'window', property: 'alert' }, { object: 'window', property: 'confirm' }],
    },
  },
)
