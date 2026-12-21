// ERZEUGT von scripts/fonts-generate.mjs, nicht von Hand ändern.
// Je Schrift und Schnitt die CSS-Dateien der @fontsource-Pakete (Zeichensätze latin und latin-ext). Vite legt die
// Schriftdateien in den eigenen Build; geladen wird eine Schrift erst, wenn sie gebraucht wird.

export const FONT_FILES: Record<string, Record<number, () => Promise<unknown>>> = {
  'Cinzel': {
    400: () => Promise.all([import('@fontsource/cinzel/latin-400.css'), import('@fontsource/cinzel/latin-ext-400.css')]),
    600: () => Promise.all([import('@fontsource/cinzel/latin-600.css'), import('@fontsource/cinzel/latin-ext-600.css')]),
    700: () => Promise.all([import('@fontsource/cinzel/latin-700.css'), import('@fontsource/cinzel/latin-ext-700.css')]),
  },
  'Playfair Display': {
    400: () => Promise.all([import('@fontsource/playfair-display/latin-400.css'), import('@fontsource/playfair-display/latin-ext-400.css')]),
    600: () => Promise.all([import('@fontsource/playfair-display/latin-600.css'), import('@fontsource/playfair-display/latin-ext-600.css')]),
    700: () => Promise.all([import('@fontsource/playfair-display/latin-700.css'), import('@fontsource/playfair-display/latin-ext-700.css')]),
  },
  'Cormorant Garamond': {
    400: () => Promise.all([import('@fontsource/cormorant-garamond/latin-400.css'), import('@fontsource/cormorant-garamond/latin-ext-400.css')]),
    600: () => Promise.all([import('@fontsource/cormorant-garamond/latin-600.css'), import('@fontsource/cormorant-garamond/latin-ext-600.css')]),
    700: () => Promise.all([import('@fontsource/cormorant-garamond/latin-700.css'), import('@fontsource/cormorant-garamond/latin-ext-700.css')]),
  },
  'EB Garamond': {
    400: () => Promise.all([import('@fontsource/eb-garamond/latin-400.css'), import('@fontsource/eb-garamond/latin-ext-400.css')]),
    600: () => Promise.all([import('@fontsource/eb-garamond/latin-600.css'), import('@fontsource/eb-garamond/latin-ext-600.css')]),
    700: () => Promise.all([import('@fontsource/eb-garamond/latin-700.css'), import('@fontsource/eb-garamond/latin-ext-700.css')]),
  },
  'Marcellus': {
    400: () => Promise.all([import('@fontsource/marcellus/latin-400.css'), import('@fontsource/marcellus/latin-ext-400.css')]),
  },
  'Spectral': {
    400: () => Promise.all([import('@fontsource/spectral/latin-400.css'), import('@fontsource/spectral/latin-ext-400.css')]),
    600: () => Promise.all([import('@fontsource/spectral/latin-600.css'), import('@fontsource/spectral/latin-ext-600.css')]),
    700: () => Promise.all([import('@fontsource/spectral/latin-700.css'), import('@fontsource/spectral/latin-ext-700.css')]),
  },
  'Merriweather': {
    400: () => Promise.all([import('@fontsource/merriweather/latin-400.css'), import('@fontsource/merriweather/latin-ext-400.css')]),
    700: () => Promise.all([import('@fontsource/merriweather/latin-700.css'), import('@fontsource/merriweather/latin-ext-700.css')]),
  },
  'Crimson Text': {
    400: () => Promise.all([import('@fontsource/crimson-text/latin-400.css'), import('@fontsource/crimson-text/latin-ext-400.css')]),
    600: () => Promise.all([import('@fontsource/crimson-text/latin-600.css'), import('@fontsource/crimson-text/latin-ext-600.css')]),
    700: () => Promise.all([import('@fontsource/crimson-text/latin-700.css'), import('@fontsource/crimson-text/latin-ext-700.css')]),
  },
  'Bitter': {
    400: () => Promise.all([import('@fontsource/bitter/latin-400.css'), import('@fontsource/bitter/latin-ext-400.css')]),
    600: () => Promise.all([import('@fontsource/bitter/latin-600.css'), import('@fontsource/bitter/latin-ext-600.css')]),
    700: () => Promise.all([import('@fontsource/bitter/latin-700.css'), import('@fontsource/bitter/latin-ext-700.css')]),
  },
  'Libre Baskerville': {
    400: () => Promise.all([import('@fontsource/libre-baskerville/latin-400.css'), import('@fontsource/libre-baskerville/latin-ext-400.css')]),
    700: () => Promise.all([import('@fontsource/libre-baskerville/latin-700.css'), import('@fontsource/libre-baskerville/latin-ext-700.css')]),
  },
  'Lora': {
    400: () => Promise.all([import('@fontsource/lora/latin-400.css'), import('@fontsource/lora/latin-ext-400.css')]),
    600: () => Promise.all([import('@fontsource/lora/latin-600.css'), import('@fontsource/lora/latin-ext-600.css')]),
    700: () => Promise.all([import('@fontsource/lora/latin-700.css'), import('@fontsource/lora/latin-ext-700.css')]),
  },
  'PT Serif': {
    400: () => Promise.all([import('@fontsource/pt-serif/latin-400.css'), import('@fontsource/pt-serif/latin-ext-400.css')]),
    700: () => Promise.all([import('@fontsource/pt-serif/latin-700.css'), import('@fontsource/pt-serif/latin-ext-700.css')]),
  },
  'Vollkorn': {
    400: () => Promise.all([import('@fontsource/vollkorn/latin-400.css'), import('@fontsource/vollkorn/latin-ext-400.css')]),
    600: () => Promise.all([import('@fontsource/vollkorn/latin-600.css'), import('@fontsource/vollkorn/latin-ext-600.css')]),
    700: () => Promise.all([import('@fontsource/vollkorn/latin-700.css'), import('@fontsource/vollkorn/latin-ext-700.css')]),
  },
  'Alegreya': {
    400: () => Promise.all([import('@fontsource/alegreya/latin-400.css'), import('@fontsource/alegreya/latin-ext-400.css')]),
    600: () => Promise.all([import('@fontsource/alegreya/latin-600.css'), import('@fontsource/alegreya/latin-ext-600.css')]),
    700: () => Promise.all([import('@fontsource/alegreya/latin-700.css'), import('@fontsource/alegreya/latin-ext-700.css')]),
  },
  'Cardo': {
    400: () => Promise.all([import('@fontsource/cardo/latin-400.css'), import('@fontsource/cardo/latin-ext-400.css')]),
    700: () => Promise.all([import('@fontsource/cardo/latin-700.css'), import('@fontsource/cardo/latin-ext-700.css')]),
  },
  'Philosopher': {
    400: () => Promise.all([import('@fontsource/philosopher/latin-400.css'), import('@fontsource/philosopher/latin-ext-400.css')]),
    700: () => Promise.all([import('@fontsource/philosopher/latin-700.css'), import('@fontsource/philosopher/latin-ext-700.css')]),
  },
  'Cinzel Decorative': {
    400: () => Promise.all([import('@fontsource/cinzel-decorative/latin-400.css'), import('@fontsource/cinzel-decorative/latin-ext-400.css')]),
    700: () => Promise.all([import('@fontsource/cinzel-decorative/latin-700.css'), import('@fontsource/cinzel-decorative/latin-ext-700.css')]),
  },
  'IM Fell English': {
    400: () => Promise.all([import('@fontsource/im-fell-english/latin-400.css')]),
  },
  'UnifrakturMaguntia': {
    400: () => Promise.all([import('@fontsource/unifrakturmaguntia/latin-400.css')]),
  },
  'MedievalSharp': {
    400: () => Promise.all([import('@fontsource/medievalsharp/latin-400.css'), import('@fontsource/medievalsharp/latin-ext-400.css')]),
  },
  'Almendra': {
    400: () => Promise.all([import('@fontsource/almendra/latin-400.css'), import('@fontsource/almendra/latin-ext-400.css')]),
    700: () => Promise.all([import('@fontsource/almendra/latin-700.css'), import('@fontsource/almendra/latin-ext-700.css')]),
  },
  'Bree Serif': {
    400: () => Promise.all([import('@fontsource/bree-serif/latin-400.css'), import('@fontsource/bree-serif/latin-ext-400.css')]),
  },
  'Inter': {
    400: () => Promise.all([import('@fontsource/inter/latin-400.css'), import('@fontsource/inter/latin-ext-400.css')]),
    500: () => Promise.all([import('@fontsource/inter/latin-500.css'), import('@fontsource/inter/latin-ext-500.css')]),
    600: () => Promise.all([import('@fontsource/inter/latin-600.css'), import('@fontsource/inter/latin-ext-600.css')]),
  },
  'Roboto': {
    400: () => Promise.all([import('@fontsource/roboto/latin-400.css'), import('@fontsource/roboto/latin-ext-400.css')]),
    500: () => Promise.all([import('@fontsource/roboto/latin-500.css'), import('@fontsource/roboto/latin-ext-500.css')]),
    700: () => Promise.all([import('@fontsource/roboto/latin-700.css'), import('@fontsource/roboto/latin-ext-700.css')]),
  },
  'Open Sans': {
    400: () => Promise.all([import('@fontsource/open-sans/latin-400.css'), import('@fontsource/open-sans/latin-ext-400.css')]),
    600: () => Promise.all([import('@fontsource/open-sans/latin-600.css'), import('@fontsource/open-sans/latin-ext-600.css')]),
    700: () => Promise.all([import('@fontsource/open-sans/latin-700.css'), import('@fontsource/open-sans/latin-ext-700.css')]),
  },
  'Lato': {
    400: () => Promise.all([import('@fontsource/lato/latin-400.css'), import('@fontsource/lato/latin-ext-400.css')]),
    700: () => Promise.all([import('@fontsource/lato/latin-700.css'), import('@fontsource/lato/latin-ext-700.css')]),
  },
  'Nunito Sans': {
    400: () => Promise.all([import('@fontsource/nunito-sans/latin-400.css'), import('@fontsource/nunito-sans/latin-ext-400.css')]),
    600: () => Promise.all([import('@fontsource/nunito-sans/latin-600.css'), import('@fontsource/nunito-sans/latin-ext-600.css')]),
    700: () => Promise.all([import('@fontsource/nunito-sans/latin-700.css'), import('@fontsource/nunito-sans/latin-ext-700.css')]),
  },
  'Source Sans 3': {
    400: () => Promise.all([import('@fontsource/source-sans-3/latin-400.css'), import('@fontsource/source-sans-3/latin-ext-400.css')]),
    600: () => Promise.all([import('@fontsource/source-sans-3/latin-600.css'), import('@fontsource/source-sans-3/latin-ext-600.css')]),
    700: () => Promise.all([import('@fontsource/source-sans-3/latin-700.css'), import('@fontsource/source-sans-3/latin-ext-700.css')]),
  },
  'Work Sans': {
    400: () => Promise.all([import('@fontsource/work-sans/latin-400.css'), import('@fontsource/work-sans/latin-ext-400.css')]),
    500: () => Promise.all([import('@fontsource/work-sans/latin-500.css'), import('@fontsource/work-sans/latin-ext-500.css')]),
    600: () => Promise.all([import('@fontsource/work-sans/latin-600.css'), import('@fontsource/work-sans/latin-ext-600.css')]),
  },
  'Mulish': {
    400: () => Promise.all([import('@fontsource/mulish/latin-400.css'), import('@fontsource/mulish/latin-ext-400.css')]),
    600: () => Promise.all([import('@fontsource/mulish/latin-600.css'), import('@fontsource/mulish/latin-ext-600.css')]),
    700: () => Promise.all([import('@fontsource/mulish/latin-700.css'), import('@fontsource/mulish/latin-ext-700.css')]),
  },
  'Rubik': {
    400: () => Promise.all([import('@fontsource/rubik/latin-400.css'), import('@fontsource/rubik/latin-ext-400.css')]),
    500: () => Promise.all([import('@fontsource/rubik/latin-500.css'), import('@fontsource/rubik/latin-ext-500.css')]),
    700: () => Promise.all([import('@fontsource/rubik/latin-700.css'), import('@fontsource/rubik/latin-ext-700.css')]),
  },
  'Karla': {
    400: () => Promise.all([import('@fontsource/karla/latin-400.css'), import('@fontsource/karla/latin-ext-400.css')]),
    600: () => Promise.all([import('@fontsource/karla/latin-600.css'), import('@fontsource/karla/latin-ext-600.css')]),
    700: () => Promise.all([import('@fontsource/karla/latin-700.css'), import('@fontsource/karla/latin-ext-700.css')]),
  },
  'Manrope': {
    400: () => Promise.all([import('@fontsource/manrope/latin-400.css'), import('@fontsource/manrope/latin-ext-400.css')]),
    600: () => Promise.all([import('@fontsource/manrope/latin-600.css'), import('@fontsource/manrope/latin-ext-600.css')]),
    700: () => Promise.all([import('@fontsource/manrope/latin-700.css'), import('@fontsource/manrope/latin-ext-700.css')]),
  },
  'Public Sans': {
    400: () => Promise.all([import('@fontsource/public-sans/latin-400.css'), import('@fontsource/public-sans/latin-ext-400.css')]),
    600: () => Promise.all([import('@fontsource/public-sans/latin-600.css'), import('@fontsource/public-sans/latin-ext-600.css')]),
    700: () => Promise.all([import('@fontsource/public-sans/latin-700.css'), import('@fontsource/public-sans/latin-ext-700.css')]),
  },
  'Barlow': {
    400: () => Promise.all([import('@fontsource/barlow/latin-400.css'), import('@fontsource/barlow/latin-ext-400.css')]),
    600: () => Promise.all([import('@fontsource/barlow/latin-600.css'), import('@fontsource/barlow/latin-ext-600.css')]),
    700: () => Promise.all([import('@fontsource/barlow/latin-700.css'), import('@fontsource/barlow/latin-ext-700.css')]),
  },
  'Noto Sans': {
    400: () => Promise.all([import('@fontsource/noto-sans/latin-400.css'), import('@fontsource/noto-sans/latin-ext-400.css')]),
    600: () => Promise.all([import('@fontsource/noto-sans/latin-600.css'), import('@fontsource/noto-sans/latin-ext-600.css')]),
    700: () => Promise.all([import('@fontsource/noto-sans/latin-700.css'), import('@fontsource/noto-sans/latin-ext-700.css')]),
  },
  'PT Sans': {
    400: () => Promise.all([import('@fontsource/pt-sans/latin-400.css'), import('@fontsource/pt-sans/latin-ext-400.css')]),
    700: () => Promise.all([import('@fontsource/pt-sans/latin-700.css'), import('@fontsource/pt-sans/latin-ext-700.css')]),
  },
  'Assistant': {
    400: () => Promise.all([import('@fontsource/assistant/latin-400.css'), import('@fontsource/assistant/latin-ext-400.css')]),
    600: () => Promise.all([import('@fontsource/assistant/latin-600.css'), import('@fontsource/assistant/latin-ext-600.css')]),
    700: () => Promise.all([import('@fontsource/assistant/latin-700.css'), import('@fontsource/assistant/latin-ext-700.css')]),
  },
  'Figtree': {
    400: () => Promise.all([import('@fontsource/figtree/latin-400.css'), import('@fontsource/figtree/latin-ext-400.css')]),
    600: () => Promise.all([import('@fontsource/figtree/latin-600.css'), import('@fontsource/figtree/latin-ext-600.css')]),
    700: () => Promise.all([import('@fontsource/figtree/latin-700.css'), import('@fontsource/figtree/latin-ext-700.css')]),
  },
  'Hanken Grotesk': {
    400: () => Promise.all([import('@fontsource/hanken-grotesk/latin-400.css'), import('@fontsource/hanken-grotesk/latin-ext-400.css')]),
    600: () => Promise.all([import('@fontsource/hanken-grotesk/latin-600.css'), import('@fontsource/hanken-grotesk/latin-ext-600.css')]),
    700: () => Promise.all([import('@fontsource/hanken-grotesk/latin-700.css'), import('@fontsource/hanken-grotesk/latin-ext-700.css')]),
  },
  'DM Sans': {
    400: () => Promise.all([import('@fontsource/dm-sans/latin-400.css'), import('@fontsource/dm-sans/latin-ext-400.css')]),
    600: () => Promise.all([import('@fontsource/dm-sans/latin-600.css'), import('@fontsource/dm-sans/latin-ext-600.css')]),
    700: () => Promise.all([import('@fontsource/dm-sans/latin-700.css'), import('@fontsource/dm-sans/latin-ext-700.css')]),
  },
}
