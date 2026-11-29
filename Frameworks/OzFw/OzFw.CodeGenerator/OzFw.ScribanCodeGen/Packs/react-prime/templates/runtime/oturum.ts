// İzin denetimi: kullanıcının izin kodları src/ayarlar.ts'ten gelir ("*" hepsi). Backend her uçta yeniden denetler.
import { ayarlar } from "@/ayarlar";

export function izinVar(kod: string | null | undefined, izinler: readonly string[] = ayarlar.izinler()): boolean {
  return !kod || izinler.includes("*") || izinler.includes(kod);
}

/** Bileşende izin denetimi: `const yazabilir = useIzin("stok.tanim.yazma")`. */
export function useIzin(kod: string | null | undefined): boolean {
  return izinVar(kod);
}
