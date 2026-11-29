// Görüntüleme biçimleri (tr-TR) ve tarih dönüşümleri.

/** "2026-11-29" → "29.11.2026" */
export function tarih(deger: string | null | undefined): string {
  if (!deger) return "";
  const [y, a, g] = deger.slice(0, 10).split("-");
  return y && a && g ? `${g}.${a}.${y}` : deger;
}

/** ISO zaman → "29.11.2026 14:05" (yerel saat). */
export function tarihSaat(deger: string | null | undefined): string {
  if (!deger) return "";
  const d = new Date(deger);
  return Number.isNaN(d.getTime()) ? deger : d.toLocaleString("tr-TR", { dateStyle: "short", timeStyle: "short" });
}

export function sayi(deger: number | null | undefined, ondalik = 2): string {
  if (deger === null || deger === undefined) return "";
  return deger.toLocaleString("tr-TR", { minimumFractionDigits: 0, maximumFractionDigits: ondalik });
}

export function evetHayir(deger: boolean | null | undefined): string {
  return deger === null || deger === undefined ? "" : deger ? "Evet" : "Hayır";
}

/** "yyyy-MM-dd" ↔ Date (yerel gün; saat dilimi kayması olmadan). */
export function tarihten(deger: string | null | undefined): Date | null {
  if (!deger) return null;
  const [y, a, g] = deger.slice(0, 10).split("-").map(Number);
  return y && a && g ? new Date(y, a - 1, g) : null;
}

export function isoTarih(d: Date): string {
  const iki = (n: number) => String(n).padStart(2, "0");
  return `${d.getFullYear()}-${iki(d.getMonth() + 1)}-${iki(d.getDate())}`;
}

/** Durum/enum değeri → okunur metin: "OnayBekliyor" → "Onay bekliyor". */
export function etiket(deger: string | null | undefined): string {
  if (!deger) return "";
  const metin = deger.replace(/([a-zçğıöşü0-9])([A-ZÇĞİÖŞÜ])/g, "$1 $2").toLocaleLowerCase("tr-TR");
  return metin.charAt(0).toLocaleUpperCase("tr-TR") + metin.slice(1);
}
