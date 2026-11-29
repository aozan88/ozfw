# Ön yüz (OzFw react-prime)

OzFw kod üreticisinin `react-prime` paketiyle modüllerin modelinden üretildi (React 19, Vite, TypeScript,
TanStack Router + Query, PrimeReact).

```bash
npm install
npm run dev        # http://localhost:5180 — /api istekleri OZFW_API adresine (varsayılan http://localhost:5000) gider
npm test           # vitest
npm run build      # vite build + tsc
```

| Yer | Sahibi |
|---|---|
| `src/ozfw/*.gen.*` | Üretici (ortak bileşenler; her üretimde yenilenir) |
| `src/moduller/<modül>/*.gen.*` | Üretici (tipler, API istemcisi, sayfalar, menü, testler) |
| `src/routes/<modül>/*.tsx` | Siz (bir kez oluşturulur; üretilen sayfayı sarar, özelleştirme yeri) |
| `src/ayarlar.ts`, `src/main.tsx`, `src/routes/__root.tsx`, `src/styles.css` | Siz (API adresi, token, izinler, düzen) |

Kimlik doğrulama ve izinler `src/ayarlar.ts`'te bağlanır: `token()` istek başlığına `Bearer` olarak eklenir,
`izinler()` menü ve düğmeleri gizler (`"*"` hepsi). Backend her uçta izinleri yeniden denetler.
