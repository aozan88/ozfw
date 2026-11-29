// Kind'a göre sayfa bileşenleri: tanım (CRUD), belge (başlık + satır, durum, komutlar), defter (ekleme + ters kayıt),
// projeksiyon (filtreli salt okunur liste). Üretilen sayfalar bunları modelden gelen alan tanımlarıyla çağırır.
import { useEffect, useState, type ReactNode } from "react";
import { Button } from "primereact/button";
import { Column } from "primereact/column";
import { DataTable, type DataTableRowClickEvent } from "primereact/datatable";
import { Dialog } from "primereact/dialog";
import { InputText } from "primereact/inputtext";
import { Tag } from "primereact/tag";
import { ApiHatasi, type Kaynak, type ListeFiltresi, type Projeksiyon, type Sayfa as SayfaVerisi, type SayfaIstegi } from "./api.gen";
import { AlanGirdisi, eksikZorunlular, Form, Hucre, type AlanTanimi } from "./alanlar.gen";
import { etiket } from "./bicim.gen";
import { bildir } from "./bildirim.gen";
import { izinVar, useIzin } from "./oturum.gen";
import { modulOneki, useIslem, useSayfali } from "./sorgu.gen";

/** Route dosyasından (src/routes/...) üretilen sayfaya verilebilen özelleştirmeler. */
export interface SayfaOzellikleri {
  /** Başlık satırına ek düğmeler. */
  araclar?: ReactNode;
  aciklama?: string;
}

type Kayit = Record<string, unknown> & { id?: string };

export function Sayfa({ baslik, aciklama, araclar, children }: { baslik: string; aciklama?: string; araclar?: ReactNode; children: ReactNode }) {
  return (
    <div className="ozfw-sayfa">
      <div className="ozfw-sayfa-baslik">
        <div>
          <h1>{baslik}</h1>
          {aciklama && <p>{aciklama}</p>}
        </div>
        <div className="flex gap-2 flex-wrap">{araclar}</div>
      </div>
      {children}
    </div>
  );
}

function Yetkisiz({ baslik }: { baslik: string }) {
  return (
    <Sayfa baslik={baslik}>
      <p>Bu sayfayı görüntüleme yetkiniz yok.</p>
    </Sayfa>
  );
}

export function Pencere({
  baslik,
  kapat,
  altlik,
  genislik = "40rem",
  children,
}: {
  baslik: ReactNode;
  kapat: () => void;
  altlik?: ReactNode;
  genislik?: string;
  children: ReactNode;
}) {
  return (
    <Dialog header={baslik} visible onHide={kapat} footer={altlik} style={{ width: genislik, maxWidth: "95vw" }} modal draggable={false}>
      {children}
    </Dialog>
  );
}

/** Durum rozeti: başlangıç durumu gri, iptal/ret kırmızı, diğerleri yeşil. */
export function DurumRozeti({ durum, durumlar, etiketler }: { durum: string | null | undefined; durumlar: readonly string[]; etiketler?: Record<string, string> }) {
  if (!durum) return null;
  const renk = durum === durumlar[0] ? "secondary" : /iptal|red|ret/i.test(durum) ? "danger" : "success";
  return <Tag value={etiketler?.[durum] ?? etiket(durum)} severity={renk} />;
}

function secili<T>(alanlar: readonly AlanTanimi<T>[], adlar: readonly string[]): AlanTanimi<T>[] {
  return adlar.map((ad) => alanlar.find((a) => a.ad === ad)).filter((a): a is AlanTanimi<T> => !!a);
}

function kolon<T>(a: AlanTanimi<T>) {
  return (
    <Column
      key={a.ad}
      field={a.ad}
      header={a.etiket}
      sortable={!!a.siralama}
      sortField={a.siralama}
      body={(x: T) => <Hucre alan={a} kayit={x} />}
      align={a.tip === "sayi" ? "right" : undefined}
    />
  );
}

function alanHatalari(hata: unknown): Record<string, string[]> {
  return hata instanceof ApiHatasi ? hata.alanlar : {};
}

function zorunluDenetimi<T>(alanlar: readonly AlanTanimi<T>[], kayit: Partial<T>): boolean {
  const eksik = eksikZorunlular(alanlar, kayit);
  if (eksik.length) bildir.uyari(`Zorunlu alanlar boş: ${eksik.join(", ")}`);
  return eksik.length === 0;
}

const yenileDugmesi = (yenile: () => void) => <Button icon="pi pi-refresh" text rounded aria-label="Yenile" onClick={yenile} />;

// --- Liste filtresi: arama kutusu + alan filtreleri (sunucuda <Varlık>Filtresi) ---

/** Listeli sayfaların ortak filtre ayarları (modelden üretilir). */
export interface ListeOzellikleri {
  /** Metin araması (?ara=...) gösterilsin mi. */
  arama?: boolean;
  /** Alan filtreleri: referans (lookup), evet/hayır, tarih aralığı, durum. */
  filtreler?: readonly AlanTanimi<ListeFiltresi>[];
}

function AramaKutusu({ deger, degisti }: { deger: string; degisti: (v: string) => void }) {
  const [metin, setMetin] = useState(deger);
  // Yazmayı bitirince (300 ms) arar
  useEffect(() => {
    const zamanlayici = setTimeout(() => metin !== deger && degisti(metin), 300);
    return () => clearTimeout(zamanlayici);
  }, [metin, deger, degisti]);
  return <InputText value={metin} onChange={(e) => setMetin(e.target.value)} placeholder="Ara" className="w-full" />;
}

/** Filtre durumu + filtreye bağlı sayfalı liste; filtre değişince liste ilk sayfaya döner. */
function useFiltreliListe<TListe>(
  kaynak: { yol: string; listele: (s: SayfaIstegi, f?: ListeFiltresi) => Promise<SayfaVerisi<TListe>> },
  arama?: boolean,
  filtreler?: readonly AlanTanimi<ListeFiltresi>[],
) {
  const [filtre, setFiltre] = useState<ListeFiltresi>({});
  const liste = useSayfali([kaynak.yol, filtre], (s) => kaynak.listele(s, filtre));
  const degistir = (yeni: ListeFiltresi) => {
    setFiltre(yeni);
    liste.basaDon();
  };
  const filtreSatiri =
    arama || filtreler?.length ? (
      <div className="ozfw-filtreler">
        {arama && (
          <label className="ozfw-alan">
            <span>Ara</span>
            <AramaKutusu deger={(filtre.ara as string | undefined) ?? ""} degisti={(ara) => degistir({ ...filtre, ara: ara || undefined })} />
          </label>
        )}
        {filtreler?.map((a) => (
          <label key={a.ad} className="ozfw-alan">
            <span>{a.etiket}</span>
            <AlanGirdisi alan={a} kayit={filtre} degisti={(ad, v) => degistir({ ...filtre, [ad]: (v as ListeFiltresi[string]) ?? undefined })} />
          </label>
        ))}
      </div>
    ) : null;
  return { liste, filtreSatiri };
}

// --- Tanım: liste + form (oluştur, güncelle, sil) ---

export interface TanimSayfasiOzellikleri<T extends { id: string }, K> extends SayfaOzellikleri, ListeOzellikleri {
  baslik: string;
  oge: string;
  kaynak: Kaynak<T, T, K>;
  alanlar: readonly AlanTanimi<T>[];
  kolonlar: readonly string[];
  govde: (kayit: Partial<T>) => K;
  okumaIzni?: string | null;
  yazmaIzni?: string | null;
}

export function TanimSayfasi<T extends { id: string }, K>(p: TanimSayfasiOzellikleri<T, K>) {
  const okuyabilir = useIzin(p.okumaIzni);
  const yazabilir = useIzin(p.yazmaIzni);
  const { liste, filtreSatiri } = useFiltreliListe(p.kaynak, p.arama, p.filtreler);
  const [kayit, setKayit] = useState<Partial<T> | null>(null);
  const [hatalar, setHatalar] = useState<Record<string, string[]>>({});
  const onek = modulOneki(p.kaynak.yol);
  const kapat = () => {
    setKayit(null);
    setHatalar({});
  };

  const kaydet = useIslem((k: Partial<T>) => (k.id ? p.kaynak.guncelle(k.id, p.govde(k)) : p.kaynak.olustur(p.govde(k))), {
    basari: `${p.oge} kaydedildi.`,
    yenile: onek,
    sonra: kapat,
    hata: (h) => setHatalar(alanHatalari(h)),
  });
  const sil = useIslem((id: string) => p.kaynak.sil(id), { basari: `${p.oge} silindi.`, yenile: onek, sonra: kapat });

  if (!okuyabilir) return <Yetkisiz baslik={p.baslik} />;
  return (
    <Sayfa
      baslik={p.baslik}
      aciklama={p.aciklama}
      araclar={
        <>
          {p.araclar}
          {yenileDugmesi(() => void liste.refetch())}
          {yazabilir && <Button label={`Yeni ${p.oge.toLocaleLowerCase("tr-TR")}`} icon="pi pi-plus" onClick={() => setKayit({})} />}
        </>
      }
    >
      {filtreSatiri}
      <DataTable {...liste.tablo} dataKey="id" size="small" stripedRows className="ozfw-tiklanabilir" onRowClick={(e: DataTableRowClickEvent) => setKayit(e.data as T)}>
        {secili(p.alanlar, p.kolonlar).map(kolon)}
      </DataTable>

      {kayit && (
        <Pencere
          baslik={kayit.id ? p.oge : `Yeni ${p.oge.toLocaleLowerCase("tr-TR")}`}
          kapat={kapat}
          altlik={
            <div className="flex justify-content-between">
              <span>
                {yazabilir && kayit.id && (
                  <Button
                    label="Sil"
                    icon="pi pi-trash"
                    severity="danger"
                    text
                    loading={sil.isPending}
                    onClick={() => window.confirm(`${p.oge} silinsin mi?`) && sil.mutate(kayit.id!)}
                  />
                )}
              </span>
              <span className="flex gap-2">
                <Button label="Kapat" text onClick={kapat} />
                {yazabilir && <Button label="Kaydet" icon="pi pi-check" loading={kaydet.isPending} onClick={() => zorunluDenetimi(p.alanlar, kayit) && kaydet.mutate(kayit)} />}
              </span>
            </div>
          }
        >
          <Form alanlar={p.alanlar} kayit={kayit} degisti={(ad, v) => setKayit({ ...kayit, [ad]: v })} salt={!yazabilir} hatalar={hatalar} />
        </Pencere>
      )}
    </Sayfa>
  );
}

// --- Belge: başlık + satırlar, durum makinesi, komutlar ---

export interface Komut {
  /** Uç adı: POST .../{id}/{ad} */
  ad: string;
  etiket: string;
  /** Komutun çalıştığı durumlar. */
  durumlar: readonly string[];
  izin?: string | null;
}

export interface BelgeSayfasiOzellikleri<TListe extends { id: string }, TDetay extends TListe, TSatir, K> extends SayfaOzellikleri, ListeOzellikleri {
  baslik: string;
  oge: string;
  kaynak: Kaynak<TListe, TDetay, K>;
  alanlar: readonly AlanTanimi<TDetay>[];
  kolonlar: readonly string[];
  satirAlanlari: readonly AlanTanimi<TSatir>[];
  govde: (kayit: Partial<TDetay>) => K;
  /** Durumlar; ilki başlangıçtır ve belge yalnızca bu durumda düzenlenir/silinir. Boşsa her zaman düzenlenir. */
  durumlar: readonly string[];
  komutlar: readonly Komut[];
  /** Belge numarası var (numbering). */
  numarali?: boolean;
  numaraEtiketi?: string;
  durumEtiketi?: string;
  /** Durum adı → görünen ad ("Onayli" → "Onaylı"); verilmeyenler addan türetilir. */
  durumEtiketleri?: Record<string, string>;
  okumaIzni?: string | null;
  yazmaIzni?: string | null;
}

/** Satır düzenleyici: her satır bir tablo satırı, alanlar hücre. */
export function SatirTablosu<TSatir>({
  alanlar,
  satirlar,
  degisti,
  salt,
}: {
  alanlar: readonly AlanTanimi<TSatir>[];
  satirlar: Partial<TSatir>[];
  degisti: (satirlar: Partial<TSatir>[]) => void;
  salt?: boolean;
}) {
  const ata = (i: number, ad: string, v: unknown) => degisti(satirlar.map((s, j) => (j === i ? { ...s, [ad]: v } : s)));
  return (
    <div className="ozfw-satirlar">
      <table>
        <thead>
          <tr>
            <th>#</th>
            {alanlar.map((a) => (
              <th key={a.ad}>
                {a.etiket}
                {a.zorunlu && a.tip !== "onay" && <b className="text-red-500"> *</b>}
              </th>
            ))}
            {!salt && <th />}
          </tr>
        </thead>
        <tbody>
          {satirlar.map((s, i) => (
            <tr key={i}>
              <td>{i + 1}</td>
              {alanlar.map((a) => (
                <td key={a.ad}>
                  <AlanGirdisi alan={a} kayit={s} degisti={(ad, v) => ata(i, ad, v)} salt={salt} />
                </td>
              ))}
              {!salt && (
                <td>
                  <Button icon="pi pi-times" text rounded severity="danger" aria-label="Satırı sil" onClick={() => degisti(satirlar.filter((_, j) => j !== i))} />
                </td>
              )}
            </tr>
          ))}
        </tbody>
      </table>
      {!salt && <Button label="Satır ekle" icon="pi pi-plus" text onClick={() => degisti([...satirlar, {}])} />}
    </div>
  );
}

export function BelgeSayfasi<TListe extends { id: string }, TDetay extends TListe, TSatir, K>(p: BelgeSayfasiOzellikleri<TListe, TDetay, TSatir, K>) {
  const okuyabilir = useIzin(p.okumaIzni);
  const yazabilir = useIzin(p.yazmaIzni);
  const { liste, filtreSatiri } = useFiltreliListe(p.kaynak, p.arama, p.filtreler);
  const [kayit, setKayit] = useState<Kayit | null>(null);
  const [hatalar, setHatalar] = useState<Record<string, string[]>>({});
  const onek = modulOneki(p.kaynak.yol);
  const kapat = () => {
    setKayit(null);
    setHatalar({});
  };
  const ac = (id: string) =>
    p.kaynak.getir(id).then(
      (d) => setKayit(d as unknown as Kayit),
      (h) => bildir.hata(h),
    );

  const govde = (k: Kayit) => p.govde(k as unknown as Partial<TDetay>);
  const kaydet = useIslem((k: Kayit) => (k.id ? p.kaynak.guncelle(k.id, govde(k)) : p.kaynak.olustur(govde(k))), {
    basari: `${p.oge} kaydedildi.`,
    yenile: onek,
    sonra: (d) => setKayit(d as unknown as Kayit),
    hata: (h) => setHatalar(alanHatalari(h)),
  });
  const sil = useIslem((id: string) => p.kaynak.sil(id), { basari: `${p.oge} silindi.`, yenile: onek, sonra: kapat });
  const komut = useIslem((k: { id: string; komut: Komut }) => p.kaynak.komut(k.id, k.komut.ad), {
    basari: false,
    yenile: onek,
    sonra: (d) => {
      const yeni = (d as unknown as Kayit).durum as string | undefined;
      bildir.basari(`${p.oge}: ${(yeni && (p.durumEtiketleri?.[yeni] ?? etiket(yeni))) || "işlem tamamlandı"}.`);
      setKayit(d as unknown as Kayit);
    },
  });
  const satirli = p.satirAlanlari.length > 0;
  const rozet = (d: string | undefined) => <DurumRozeti durum={d} durumlar={p.durumlar} etiketler={p.durumEtiketleri} />;

  if (!okuyabilir) return <Yetkisiz baslik={p.baslik} />;

  const durum = kayit?.durum as string | undefined;
  const duzenlenebilir = yazabilir && !!kayit && (!kayit.id || p.durumlar.length === 0 || durum === p.durumlar[0]);
  const satirlar = (kayit?.satirlar as Partial<TSatir>[] | undefined) ?? [];
  const kaydetTikla = () => {
    if (!kayit || !zorunluDenetimi(p.alanlar, kayit as Partial<TDetay>)) return;
    const eksik = satirlar.flatMap((s, i) => eksikZorunlular(p.satirAlanlari, s).map((e) => `${i + 1}. satır ${e}`));
    if (eksik.length) {
      bildir.uyari(`Zorunlu alanlar boş: ${eksik.join(", ")}`);
      return;
    }
    kaydet.mutate(kayit);
  };

  // DataTable kolonları doğrudan çocuk olmalı (fragment içindeki Column çizilmez): dizi olarak verilir
  const listeKolonlari = [
    ...(p.numarali ? [<Column key="numara" field="numara" header={p.numaraEtiketi ?? "Numara"} sortable sortField="numara" />] : []),
    ...secili(p.alanlar, p.kolonlar).map(kolon),
    ...(p.durumlar.length > 0
      ? [<Column key="durum" header={p.durumEtiketi ?? "Durum"} body={(x: TListe) => rozet((x as unknown as Kayit).durum as string)} />]
      : []),
  ];

  return (
    <Sayfa
      baslik={p.baslik}
      aciklama={p.aciklama}
      araclar={
        <>
          {p.araclar}
          {yenileDugmesi(() => void liste.refetch())}
          {yazabilir && <Button label={`Yeni ${p.oge.toLocaleLowerCase("tr-TR")}`} icon="pi pi-plus" onClick={() => setKayit(satirli ? { satirlar: [{}] } : {})} />}
        </>
      }
    >
      {filtreSatiri}
      <DataTable {...liste.tablo} dataKey="id" size="small" stripedRows className="ozfw-tiklanabilir" onRowClick={(e: DataTableRowClickEvent) => void ac((e.data as TListe).id)}>
        {listeKolonlari}
      </DataTable>

      {kayit && (
        <Pencere
          genislik="64rem"
          baslik={
            <span className="flex align-items-center gap-2">
              {kayit.id ? `${p.oge}${kayit.numara ? ` ${String(kayit.numara)}` : ""}` : `Yeni ${p.oge.toLocaleLowerCase("tr-TR")}`}
              {rozet(durum)}
            </span>
          }
          kapat={kapat}
          altlik={
            <div className="flex justify-content-between flex-wrap gap-2">
              <span className="flex gap-2">
                {kayit.id &&
                  p.komutlar
                    .filter((k) => durum !== undefined && k.durumlar.includes(durum) && izinVar(k.izin))
                    .map((k) => <Button key={k.ad} label={k.etiket} outlined loading={komut.isPending} onClick={() => komut.mutate({ id: kayit.id!, komut: k })} />)}
                {duzenlenebilir && kayit.id && (
                  <Button label="Sil" icon="pi pi-trash" severity="danger" text loading={sil.isPending} onClick={() => window.confirm(`${p.oge} silinsin mi?`) && sil.mutate(kayit.id!)} />
                )}
              </span>
              <span className="flex gap-2">
                <Button label="Kapat" text onClick={kapat} />
                {duzenlenebilir && <Button label="Kaydet" icon="pi pi-check" loading={kaydet.isPending} onClick={kaydetTikla} />}
              </span>
            </div>
          }
        >
          <Form alanlar={p.alanlar} kayit={kayit as Partial<TDetay>} degisti={(ad, v) => setKayit({ ...kayit, [ad]: v })} salt={!duzenlenebilir} hatalar={hatalar} />
          {satirli && (
            <>
              <h3 className="ozfw-alt-baslik">Satırlar</h3>
              <SatirTablosu alanlar={p.satirAlanlari} satirlar={satirlar} degisti={(s) => setKayit({ ...kayit, satirlar: s })} salt={!duzenlenebilir} />
            </>
          )}
        </Pencere>
      )}
    </Sayfa>
  );
}

// --- Defter: yalnızca ekleme; düzeltme ters kayıtla ---

export interface DefterSayfasiOzellikleri<T extends { id: string; tersKaydiId: string | null }, K> extends SayfaOzellikleri, ListeOzellikleri {
  baslik: string;
  oge: string;
  kaynak: Kaynak<T, T, K>;
  alanlar: readonly AlanTanimi<T>[];
  kolonlar: readonly string[];
  govde: (kayit: Partial<T>) => K;
  okumaIzni?: string | null;
  yazmaIzni?: string | null;
}

export function DefterSayfasi<T extends { id: string; tersKaydiId: string | null }, K>(p: DefterSayfasiOzellikleri<T, K>) {
  const okuyabilir = useIzin(p.okumaIzni);
  const yazabilir = useIzin(p.yazmaIzni);
  const { liste, filtreSatiri } = useFiltreliListe(p.kaynak, p.arama, p.filtreler);
  const [kayit, setKayit] = useState<Partial<T> | null>(null);
  const [hatalar, setHatalar] = useState<Record<string, string[]>>({});
  const onek = modulOneki(p.kaynak.yol);
  const kapat = () => {
    setKayit(null);
    setHatalar({});
  };

  const ekle = useIslem((k: Partial<T>) => p.kaynak.olustur(p.govde(k)), {
    basari: `${p.oge} eklendi.`,
    yenile: onek,
    sonra: kapat,
    hata: (h) => setHatalar(alanHatalari(h)),
  });
  const tersKayit = useIslem((id: string) => p.kaynak.komut(id, "ters-kayit"), { basari: "Ters kayıt oluşturuldu.", yenile: onek, sonra: kapat });

  if (!okuyabilir) return <Yetkisiz baslik={p.baslik} />;
  return (
    <Sayfa
      baslik={p.baslik}
      aciklama={p.aciklama}
      araclar={
        <>
          {p.araclar}
          {yenileDugmesi(() => void liste.refetch())}
          {yazabilir && <Button label="Yeni kayıt" icon="pi pi-plus" onClick={() => setKayit({})} />}
        </>
      }
    >
      {filtreSatiri}
      <DataTable {...liste.tablo} dataKey="id" size="small" stripedRows className="ozfw-tiklanabilir" onRowClick={(e: DataTableRowClickEvent) => setKayit(e.data as T)}>
        {secili(p.alanlar, p.kolonlar).map(kolon)}
        <Column header="" body={(x: T) => (x.tersKaydiId ? <Tag value="Ters çevrildi" severity="warning" /> : null)} />
      </DataTable>

      {kayit && (
        <Pencere
          baslik={kayit.id ? p.oge : `Yeni ${p.oge.toLocaleLowerCase("tr-TR")}`}
          kapat={kapat}
          altlik={
            <div className="flex justify-content-between">
              <span>
                {yazabilir && kayit.id && !kayit.tersKaydiId && (
                  <Button
                    label="Ters kayıt"
                    icon="pi pi-replay"
                    severity="warning"
                    outlined
                    loading={tersKayit.isPending}
                    onClick={() => window.confirm("Bu kaydın ters kaydı oluşturulsun mu?") && tersKayit.mutate(kayit.id!)}
                  />
                )}
              </span>
              <span className="flex gap-2">
                <Button label="Kapat" text onClick={kapat} />
                {yazabilir && !kayit.id && <Button label="Ekle" icon="pi pi-check" loading={ekle.isPending} onClick={() => zorunluDenetimi(p.alanlar, kayit) && ekle.mutate(kayit)} />}
              </span>
            </div>
          }
        >
          <Form alanlar={p.alanlar} kayit={kayit} degisti={(ad, v) => setKayit({ ...kayit, [ad]: v })} salt={!!kayit.id || !yazabilir} hatalar={hatalar} />
        </Pencere>
      )}
    </Sayfa>
  );
}

// --- Projeksiyon: filtreli salt okunur liste ---

export interface ProjeksiyonSayfasiOzellikleri<T extends { id: string }, F> extends SayfaOzellikleri {
  baslik: string;
  kaynak: Projeksiyon<T, F>;
  alanlar: readonly AlanTanimi<T>[];
  filtreler: readonly AlanTanimi<F>[];
  okumaIzni?: string | null;
}

export function ProjeksiyonSayfasi<T extends { id: string }, F>(p: ProjeksiyonSayfasiOzellikleri<T, F>) {
  const okuyabilir = useIzin(p.okumaIzni);
  const [filtre, setFiltre] = useState<Partial<F>>({});
  const liste = useSayfali([p.kaynak.yol, filtre], (s) => p.kaynak.listele(s, filtre));

  if (!okuyabilir) return <Yetkisiz baslik={p.baslik} />;
  return (
    <Sayfa baslik={p.baslik} aciklama={p.aciklama} araclar={<>{p.araclar}{yenileDugmesi(() => void liste.refetch())}</>}>
      {p.filtreler.length > 0 && (
        <div className="ozfw-filtreler">
          {p.filtreler.map((a) => (
            <label key={a.ad} className="ozfw-alan">
              <span>{a.etiket}</span>
              <AlanGirdisi
                alan={a}
                kayit={filtre}
                degisti={(ad, v) => {
                  setFiltre({ ...filtre, [ad]: v });
                  liste.basaDon();
                }}
              />
            </label>
          ))}
        </div>
      )}
      <DataTable {...liste.tablo} dataKey="id" size="small" stripedRows>
        {p.alanlar.map(kolon)}
      </DataTable>
    </Sayfa>
  );
}
