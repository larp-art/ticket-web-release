import { useEditor, EditorContent } from '@tiptap/react'
import StarterKit from '@tiptap/starter-kit'
import Image from '@tiptap/extension-image'
import Link from '@tiptap/extension-link'
import TextAlign from '@tiptap/extension-text-align'
import Underline from '@tiptap/extension-underline'
import { useEffect, useImperativeHandle, forwardRef, useState } from 'react'
import { useTranslation } from 'react-i18next'
import MediaPickerModal from './MediaPickerModal'
import { isMailLink, mailtoHref } from '../utils/mailLink'

interface Props {
  value: string
  onChange: (html: string) => void
  minHeight?: number
  onFocus?: () => void
}

export interface RichTextEditorHandle {
  insertContent: (text: string) => void
  focus: () => void
}

const RichTextEditor = forwardRef<RichTextEditorHandle, Props>(function RichTextEditor({ value, onChange, minHeight = 300, onFocus }, ref) {
  const { t } = useTranslation()
  const [mediaPickerOpen, setMediaPickerOpen] = useState(false)
  const editor = useEditor({
    extensions: [
      StarterKit.configure({ link: false, underline: false }),
      Underline,
      Image,
      Link.configure({ openOnClick: false }),
      TextAlign.configure({ types: ['heading', 'paragraph'] }),
    ],
    content: value,
    onUpdate: ({ editor }) => onChange(editor.getHTML()),
    onFocus: () => onFocus?.(),
  })

  useEffect(() => {
    if (editor && value !== editor.getHTML()) {
      editor.commands.setContent(value, { emitUpdate: false })
    }
  }, [editor, value])

  useImperativeHandle(ref, () => ({
    insertContent: (text: string) => {
      editor?.chain().focus().insertContent(text).run()
    },
    focus: () => {
      editor?.commands.focus()
    },
  }), [editor])

  if (!editor) return null

  const setLink = () => {
    const input = window.prompt(t('admin.richText.linkPrompt'), editor.getAttributes('link').href)
    if (input === null) return
    const url = isMailLink(input) ? mailtoHref(input) : input.trim()
    if (url === '') { editor.chain().focus().unsetLink().run(); return }
    // Steht der Cursor ohne Markierung im Link, den ganzen Link ändern, sonst ginge die Eingabe verloren
    editor.chain().focus().extendMarkRange('link').setLink({ href: url }).run()
  }

  const toolbarBtn = (active: boolean) =>
    `px-2 py-[0.3rem] border border-ac-line-mid rounded text-fg-strong text-xs cursor-pointer font-inherit ${active ? 'bg-red font-bold' : 'bg-ac-line-soft font-normal'}`

  const divider = <div className="w-px bg-ac-line-mid mx-[0.2rem]" />

  return (
    <div className="border border-ac-line-mid rounded overflow-hidden">
      {/* Toolbar */}
      <div className="flex flex-wrap gap-[0.3rem] p-2 bg-ac-surface border-b border-ac-line-soft">
        <button type="button" onClick={() => editor.chain().focus().toggleBold().run()} title={t('admin.richText.bold')} aria-label={t('admin.richText.bold')} className={toolbarBtn(editor.isActive('bold'))}><strong>B</strong></button>
        <button type="button" onClick={() => editor.chain().focus().toggleItalic().run()} title={t('admin.richText.italic')} aria-label={t('admin.richText.italic')} className={toolbarBtn(editor.isActive('italic'))}><em>I</em></button>
        <button type="button" onClick={() => editor.chain().focus().toggleUnderline().run()} title={t('admin.richText.underline')} aria-label={t('admin.richText.underline')} className={toolbarBtn(editor.isActive('underline'))}><u>U</u></button>
        {divider}
        <button type="button" onClick={() => editor.chain().focus().toggleHeading({ level: 2 }).run()} title={t('admin.richText.heading2')} className={toolbarBtn(editor.isActive('heading', { level: 2 }))}>H2</button>
        <button type="button" onClick={() => editor.chain().focus().toggleHeading({ level: 3 }).run()} title={t('admin.richText.heading3')} className={toolbarBtn(editor.isActive('heading', { level: 3 }))}>H3</button>
        {divider}
        <button type="button" onClick={() => editor.chain().focus().toggleBulletList().run()} className={toolbarBtn(editor.isActive('bulletList'))}>{t('admin.richText.bulletList')}</button>
        <button type="button" onClick={() => editor.chain().focus().toggleOrderedList().run()} className={toolbarBtn(editor.isActive('orderedList'))}>{t('admin.richText.orderedList')}</button>
        {divider}
        <button type="button" onClick={() => editor.chain().focus().setTextAlign('left').run()} title={t('admin.richText.alignLeft')} aria-label={t('admin.richText.alignLeft')} className={toolbarBtn(editor.isActive({ textAlign: 'left' }))}>⬅</button>
        <button type="button" onClick={() => editor.chain().focus().setTextAlign('center').run()} title={t('admin.richText.alignCenter')} aria-label={t('admin.richText.alignCenter')} className={toolbarBtn(editor.isActive({ textAlign: 'center' }))}>↔</button>
        <button type="button" onClick={() => editor.chain().focus().setTextAlign('right').run()} title={t('admin.richText.alignRight')} aria-label={t('admin.richText.alignRight')} className={toolbarBtn(editor.isActive({ textAlign: 'right' }))}>➡</button>
        {divider}
        <button type="button" onClick={setLink} className={toolbarBtn(editor.isActive('link'))}>{t('admin.richText.link')}</button>
        <button type="button" onClick={() => setMediaPickerOpen(true)} className={toolbarBtn(false)}>{t('admin.richText.image')}</button>
        {divider}
        <button type="button" onClick={() => editor.chain().focus().undo().run()} title={t('admin.richText.undo')} aria-label={t('admin.richText.undo')} className={toolbarBtn(false)}>↩</button>
        <button type="button" onClick={() => editor.chain().focus().redo().run()} title={t('admin.richText.redo')} aria-label={t('admin.richText.redo')} className={toolbarBtn(false)}>↪</button>
      </div>

      {/* Editor */}
      <EditorContent editor={editor} style={{ minHeight }} />

      {mediaPickerOpen && (
        <MediaPickerModal
          filter="image"
          onClose={() => setMediaPickerOpen(false)}
          onSelect={(url) => {
            editor.chain().focus().setImage({ src: url }).run()
            setMediaPickerOpen(false)
          }}
        />
      )}

      <style>{`
        .tiptap { padding: 1rem; outline: none; min-height: ${minHeight}px; font-family: var(--font-body); color: var(--ac-fg-strong); background: var(--ac-raised); }
        .tiptap h2 { font-family: var(--font-heading); font-size: 1.4rem; margin: 1.2rem 0 0.5rem; color: var(--ac-fg-strong); }
        .tiptap h3 { font-family: var(--font-heading); font-size: 1.1rem; margin: 1rem 0 0.4rem; color: var(--ac-fg-strong); }
        .tiptap p { margin-bottom: 0.75rem; }
        .tiptap ul, .tiptap ol { padding-left: 1.5rem; margin-bottom: 0.75rem; }
        .tiptap img { max-width: 100%; border-radius: 6px; margin: 0.5rem 0; }
        .tiptap a { color: var(--ac-fg-warning-dim); text-decoration: underline; }
        .tiptap strong { color: var(--ac-fg-strong); }
        .tiptap em { color: var(--ac-fg-normal); }
      `}</style>
    </div>
  )
})

export default RichTextEditor
