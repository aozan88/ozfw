// OzFw.Modular REST istemcisi: ApiResponse zarfını açar, PagedResult listeleri ve komut uçlarını tipli sunar.
import { ayarlar } from "@/ayarlar";
import { gelistirmeOturumu } from "./oturum.gen";

/** Backend'in ApiResponse zarfındaki hata; `alanlar` doğrulama hatalarıdır (alan adı → mesajlar). */
export class ApiHatasi extends Error {
  readonly durum: number;
  readonly alanlar: Record<string, string[]>;

  constructor(message: string, durum: number, alanlar: Record<string, string[]> = {}) {
    super(message);
    this.name = "ApiHatasi";
    this.durum = durum;
    this.alanlar = alanlar;
  }
}

/** OzFw.Modular PagedResult. */
export interface Sayfa<T> {
  items: T[];
  totalCount: number;
  page: number;
  pageSize: number;
}

/** OzFw.Modular PageRequest (sorgu dizesi). `sort`: alan adının küçük harfi ("kod", "numara"). */
export interface SayfaIstegi {
  page: number;
  pageSize: number;
  sort?: string;
  desc?: boolean;
}

export interface Secenek {
  label: string;
  value: string;
}

/** Lookup kaynağı: önbellek anahtarı + yükleyici. Her modülün api.gen.ts'i varlıkları için üretir. */
export interface Secenekler {
  anahtar: readonly unknown[];
  yukle: () => Promise<Secenek[]>;
}

type Zarf<T> = { success?: boolean; data?: T | null; message?: string | null; errors?: Record<string, string[]> | null; title?: string };

type Sorgu = Record<string, string | number | boolean | null | undefined>;

export function sorguDizesi(sorgu?: Sorgu): string {
  if (!sorgu) return "";
  const parcalar = Object.entries(sorgu)
    .filter(([, v]) => v !== undefined && v !== null && v !== "")
    .map(([k, v]) => `${encodeURIComponent(k)}=${encodeURIComponent(String(v))}`);
  return parcalar.length ? `?${parcalar.join("&")}` : "";
}

function durumMesaji(durum: number): string {
  switch (durum) {
    case 401:
      return "Oturum açmanız gerekiyor.";
    case 403:
      return "Bu işlem için yetkiniz yok.";
    case 404:
      return "Kayıt bulunamadı.";
    case 409:
      return "Kayıt bu işlem için uygun durumda değil.";
    default:
      return `İstek başarısız (${durum}).`;
  }
}

/**
 * Tek istek: başarılıysa zarfın `data` alanını döner, değilse {@link ApiHatasi} fırlatır. Geliştirmede 401 alınırsa
 * geliştirme token'ı yenilenip istek bir kez tekrarlanır.
 */
export async function istek<T>(yontem: "GET" | "POST" | "PUT" | "DELETE", yol: string, govde?: unknown, sorgu?: Sorgu, tekrar = false): Promise<T> {
  const basliklar: Record<string, string> = { Accept: "application/json" };
  if (govde !== undefined) basliklar["Content-Type"] = "application/json";
  const token = ayarlar.token();
  if (token) basliklar.Authorization = `Bearer ${token}`;

  const yanit = await fetch(`${ayarlar.apiTabanAdresi}${yol}${sorguDizesi(sorgu)}`, {
    method: yontem,
    headers: basliklar,
    body: govde === undefined ? undefined : JSON.stringify(govde),
  });
  if (yanit.status === 401 && !tekrar && (await gelistirmeOturumu(true))) return istek<T>(yontem, yol, govde, sorgu, true);

  let zarf: Zarf<T> | undefined;
  try {
    zarf = (await yanit.json()) as Zarf<T>;
  } catch {
    zarf = undefined;
  }
  if (yanit.ok && zarf?.success !== false) return (zarf?.data ?? null) as T;
  throw new ApiHatasi(zarf?.message ?? zarf?.title ?? durumMesaji(yanit.status), yanit.status, zarf?.errors ?? {});
}

/** Liste filtresi (sorgu dizesi): `ara` metin araması, diğerleri alan filtresi (`<Varlık>Filtresi`). */
export type ListeFiltresi = Record<string, string | number | boolean | null | undefined>;

/** Bir aggregate'in REST uçları (modular-rest): liste, detay, oluştur, güncelle, sil, komut. */
export interface Kaynak<TListe, TDetay, TKaydet> {
  yol: string;
  listele: (s: SayfaIstegi, filtre?: ListeFiltresi) => Promise<Sayfa<TListe>>;
  getir: (id: string) => Promise<TDetay>;
  olustur: (govde: TKaydet) => Promise<TDetay>;
  guncelle: (id: string, govde: TKaydet) => Promise<TDetay>;
  sil: (id: string) => Promise<null>;
  /** POST {yol}/{id}/{komut}: onayla, iptal, ters-kayit ... */
  komut: (id: string, komut: string) => Promise<TDetay>;
  /** Lookup için ilk 500 kayıt, `etiket` ile. */
  secenekler: (etiket: (x: TListe) => string, sirala?: string) => Promise<Secenek[]>;
}

export function kaynak<TListe extends { id: string }, TDetay = TListe, TKaydet = unknown>(yol: string): Kaynak<TListe, TDetay, TKaydet> {
  const listele = (s: SayfaIstegi, filtre?: ListeFiltresi) =>
    istek<Sayfa<TListe>>("GET", yol, undefined, { page: s.page, pageSize: s.pageSize, sort: s.sort, desc: s.desc || undefined, ...filtre });
  return {
    yol,
    listele,
    getir: (id) => istek<TDetay>("GET", `${yol}/${id}`),
    olustur: (govde) => istek<TDetay>("POST", yol, govde),
    guncelle: (id, govde) => istek<TDetay>("PUT", `${yol}/${id}`, govde),
    sil: (id) => istek<null>("DELETE", `${yol}/${id}`),
    komut: (id, komut) => istek<TDetay>("POST", `${yol}/${id}/${komut}`),
    secenekler: async (etiket, sirala) =>
      (await listele({ page: 1, pageSize: 500, sort: sirala })).items.map((x) => ({ value: x.id, label: etiket(x) })),
  };
}

/** Defter projeksiyonu (bakiye/özet): yalnızca filtreli liste. */
export interface Projeksiyon<T, TFiltre> {
  yol: string;
  listele: (s: SayfaIstegi, filtre: Partial<TFiltre>) => Promise<Sayfa<T>>;
}

export function projeksiyon<T, TFiltre extends Record<string, string | number | boolean | null | undefined>>(yol: string): Projeksiyon<T, TFiltre> {
  return {
    yol,
    listele: (s, filtre) =>
      istek<Sayfa<T>>("GET", yol, undefined, { page: s.page, pageSize: s.pageSize, sort: s.sort, desc: s.desc || undefined, ...filtre }),
  };
}
