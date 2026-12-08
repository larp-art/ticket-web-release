interface ToggleSwitchProps {
  checked: boolean
  onChange?: (checked: boolean) => void
  disabled?: boolean
  label: string
  title?: string
}

export default function ToggleSwitch({ checked, onChange, disabled, label, title }: ToggleSwitchProps) {
  return (
    <button type="button" role="switch" aria-checked={checked} aria-label={label} title={title} disabled={disabled}
      onClick={() => onChange?.(!checked)}
      className={`relative inline-flex shrink-0 h-5 w-9 rounded-full border-0 p-0 transition-colors ${checked ? 'bg-[#4466ff]' : 'bg-[color:var(--ac-333333,#333333)]'} ${disabled ? 'opacity-50 cursor-not-allowed' : 'cursor-pointer'}`}>
      <span className={`absolute top-0.5 h-4 w-4 rounded-full bg-white transition-all ${checked ? 'left-[18px]' : 'left-0.5'}`} />
    </button>
  )
}
