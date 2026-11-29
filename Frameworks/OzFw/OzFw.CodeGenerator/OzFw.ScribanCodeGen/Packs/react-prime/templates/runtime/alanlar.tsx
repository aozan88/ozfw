// Modelden üretilen alan tanımları (AlanTanimi) için form girdileri, lookup ve tablo hücresi.
import type { ReactNode } from "react";
import { Calendar } from "primereact/calendar";
import { Checkbox } from "primereact/checkbox";
import { Dropdown } from "primereact/dropdown";
import { InputNumber } from "primereact/inputnumber";
import { InputText } from "primereact/inputtext";
import { InputTextarea } from "primereact/inputtextarea";
import type { Secenekler } from "./api.gen";
import { evetHayir, isoTarih, sayi, tarih, tarihSaat, tarihten } from "./bicim.gen";
import { useSecenekler } from "./sorgu.gen";

export type AlanTipi = "metin" | "uzunMetin" | "sayi" | "onay" | "tarih" | "tarihSaat" | "referans" | "guid" | "ikili" | "secim";

/** Sabit seçim listesi öğesi (durum, evet/hayır filtresi). */
export interface Secim {
  label: string;
  value: string | boolean;
}

/** Evet/Hayır filtresi (boş: hepsi). */
export const evetHayirSecimleri: Secim[] = [
  { label: "Evet", value: true },
  { label: "Hayır", value: false },
];

/** Bir DTO alanının ekran tanımı (modelden üretilir). */
export interface AlanTanimi<T> {
  ad: Extract<keyof T, string>;
  etiket: string;
  tip: AlanTipi;
  zorunlu?: boolean;
  /** Metin: azami uzunluk. */
  azami?: number;
  /** Sayı: ondalık hane (0 = tam sayı). */
  ondalik?: number;
  /** Sunucu sıralama anahtarı; yoksa sıralanamaz. */
  siralama?: string;
  /** Referans alanı: lookup kaynağı. */
  secenekler?: Secenekler;
  /** Seçim alanı: sabit seçenekler. */
  secimler?: Secim[];
}

type Kayit = Record<string, unknown>;

const deger = <T,>(kayit: T, ad: string): unknown => (kayit as Kayit)[ad];

/** Zorunlu olup boş kalan alanların etiketleri (kaydetmeden önce). */
export function eksikZorunlular<T>(alanlar: readonly AlanTanimi<T>[], kayit: Partial<T>): string[] {
  return alanlar
    .filter((a) => a.zorunlu && a.tip !== "onay")
    .filter((a) => {
      const d = deger(kayit, a.ad);
      return d === undefined || d === null || (typeof d === "string" && d.trim() === "");
    })
    .map((a) => a.etiket);
}

/** Lookup değerinin etiketi (tablo hücresi). */
function ReferansEtiketi({ kaynak, id }: { kaynak?: Secenekler; id: unknown }) {
  const secenekler = useSecenekler(kaynak);
  if (typeof id !== "string" || !id) return null;
  return <>{secenekler.data?.find((s) => s.value === id)?.label ?? id.slice(0, 8)}</>;
}

/** Tablo hücresi: alan tipine göre biçimli değer. */
export function Hucre<T>({ alan, kayit }: { alan: AlanTanimi<T>; kayit: T }): ReactNode {
  const d = deger(kayit, alan.ad);
  switch (alan.tip) {
    case "referans":
      return <ReferansEtiketi kaynak={alan.secenekler} id={d} />;
    case "sayi":
      return sayi(d as number | null, alan.ondalik ?? 0);
    case "onay":
      return evetHayir(d as boolean | null);
    case "tarih":
      return tarih(d as string | null);
    case "tarihSaat":
      return tarihSaat(d as string | null);
    case "ikili":
      return d ? "(veri)" : "";
    case "secim":
      return alan.secimler?.find((s) => s.value === d)?.label ?? (d === null || d === undefined ? "" : String(d));
    default:
      return d === null || d === undefined ? "" : String(d);
  }
}

function Referans({ kaynak, deger: d, degisti, salt }: { kaynak?: Secenekler; deger: unknown; degisti: (v: string | null) => void; salt?: boolean }) {
  const secenekler = useSecenekler(kaynak);
  return (
    <Dropdown
      value={(d as string | null) ?? null}
      options={secenekler.data ?? []}
      onChange={(e) => degisti((e.value as string | null) ?? null)}
      filter
      showClear
      loading={secenekler.isLoading}
      disabled={salt}
      placeholder="Seçiniz"
      className="w-full"
    />
  );
}

/** Tek alanın girdisi. */
export function AlanGirdisi<T>({ alan, kayit, degisti, salt }: { alan: AlanTanimi<T>; kayit: Partial<T>; degisti: (ad: string, v: unknown) => void; salt?: boolean }) {
  const d = deger(kayit, alan.ad);
  const ata = (v: unknown) => degisti(alan.ad, v);
  switch (alan.tip) {
    case "uzunMetin":
      return <InputTextarea value={(d as string) ?? ""} onChange={(e) => ata(e.target.value)} maxLength={alan.azami} rows={2} autoResize disabled={salt} className="w-full" />;
    case "sayi":
      return (
        <InputNumber
          value={(d as number | null) ?? null}
          onValueChange={(e) => ata(e.value ?? null)}
          locale="tr-TR"
          minFractionDigits={0}
          maxFractionDigits={alan.ondalik ?? 0}
          disabled={salt}
          className="w-full"
          inputClassName="w-full"
        />
      );
    case "onay":
      return <Checkbox checked={!!d} onChange={(e) => ata(!!e.checked)} disabled={salt} />;
    case "tarih":
      return <Calendar value={tarihten(d as string | null)} onChange={(e) => ata(e.value ? isoTarih(e.value as Date) : null)} dateFormat="dd.mm.yy" showIcon disabled={salt} className="w-full" />;
    case "tarihSaat":
      return (
        <Calendar
          value={d ? new Date(d as string) : null}
          onChange={(e) => ata(e.value ? (e.value as Date).toISOString() : null)}
          showTime
          hourFormat="24"
          dateFormat="dd.mm.yy"
          showIcon
          disabled={salt}
          className="w-full"
        />
      );
    case "referans":
      return <Referans kaynak={alan.secenekler} deger={d} degisti={ata} salt={salt} />;
    case "secim":
      return (
        <Dropdown
          value={d ?? null}
          options={alan.secimler ?? []}
          onChange={(e) => ata(e.value ?? null)}
          showClear
          disabled={salt}
          placeholder="Hepsi"
          className="w-full"
        />
      );
    case "ikili":
      return <span className="text-500">İkili veri bu formda düzenlenmez.</span>;
    default:
      return <InputText value={(d as string) ?? ""} onChange={(e) => ata(e.target.value)} maxLength={alan.azami} disabled={salt} className="w-full" />;
  }
}

/** Etiketli alan ızgarası; `hatalar` sunucu doğrulama hatalarıdır (alan adı → mesajlar). */
export function Form<T>({
  alanlar,
  kayit,
  degisti,
  salt,
  hatalar = {},
  ek,
}: {
  alanlar: readonly AlanTanimi<T>[];
  kayit: Partial<T>;
  degisti: (ad: string, v: unknown) => void;
  salt?: boolean;
  hatalar?: Record<string, string[]>;
  ek?: ReactNode;
}) {
  const hataFor = (ad: string) => Object.entries(hatalar).find(([k]) => k.toLowerCase() === ad.toLowerCase())?.[1];
  return (
    <div className="ozfw-form">
      {alanlar
        .filter((a) => a.tip !== "ikili")
        .map((a) => (
          <label key={a.ad} className={`ozfw-alan${a.tip === "uzunMetin" ? " genis" : ""}`}>
            <span>
              {a.etiket}
              {a.zorunlu && a.tip !== "onay" && <b className="text-red-500"> *</b>}
            </span>
            <AlanGirdisi alan={a} kayit={kayit} degisti={degisti} salt={salt} />
            {hataFor(a.ad)?.map((m) => (
              <small key={m} className="text-red-500">
                {m}
              </small>
            ))}
          </label>
        ))}
      {ek}
    </div>
  );
}
