// İzin denetimi ve geliştirme oturumu: izin kodları src/ayarlar.ts'ten gelir ("*" hepsi). Backend her uçta yeniden denetler.
import { ayarlar } from "@/ayarlar";

export function izinVar(kod: string | null | undefined, izinler: readonly string[] = ayarlar.izinler()): boolean {
  return !kod || izinler.includes("*") || izinler.includes(kod);
}

/** Bileşende izin denetimi: `const yazabilir = useIzin("stok.tanim.yazma")`. */
export function useIzin(kod: string | null | undefined): boolean {
  return izinVar(kod);
}

/**
 * Yalnızca geliştirme (Vite DEV): token yoksa (ya da `yenile` ile süresi dolmuşsa) Development host'unun
 * POST /api/dev/token ucundan alır ve ayarlar.tokenKaydet ile saklar. Üretim derlemesinde hiçbir şey yapmaz.
 */
export async function gelistirmeOturumu(yenile = false): Promise<boolean> {
  if (!import.meta.env.DEV || (!yenile && ayarlar.token())) return false;
  try {
    const yanit = await fetch(`${ayarlar.apiTabanAdresi}/api/dev/token`, { method: "POST" });
    if (!yanit.ok) return false;
    const zarf = (await yanit.json()) as { data?: { accessToken?: string } };
    const token = zarf.data?.accessToken;
    if (!token) return false;
    ayarlar.tokenKaydet(token);
    return true;
  } catch {
    return false;
  }
}
