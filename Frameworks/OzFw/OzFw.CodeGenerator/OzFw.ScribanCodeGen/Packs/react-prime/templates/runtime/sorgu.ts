// TanStack Query yardımcıları: sayfalı liste, lookup önbelleği, işlem (kaydet/onayla) + bildirim + yenileme.
import { useState } from "react";
import { keepPreviousData, QueryClient, useMutation, useQuery, useQueryClient, type QueryKey } from "@tanstack/react-query";
import type { DataTablePageEvent, DataTableSortEvent } from "primereact/datatable";
import { ApiHatasi, type Sayfa, type SayfaIstegi, type Secenekler } from "./api.gen";
import { bildir, hataMesaji } from "./bildirim.gen";

export function yeniQueryClient(): QueryClient {
  return new QueryClient({
    defaultOptions: {
      queries: {
        refetchOnWindowFocus: false,
        staleTime: 15_000,
        // 4xx tekrar denenmez
        retry: (sayi, hata) => !(hata instanceof ApiHatasi && hata.durum < 500) && sayi < 2,
      },
    },
  });
}

/** Sunucu tarafı sayfalı + sıralı liste; `tablo` PrimeReact DataTable'a yayılır. */
export function useSayfali<T>(anahtar: QueryKey, fn: (s: SayfaIstegi) => Promise<Sayfa<T>>, boyut = 20) {
  const [durum, setDurum] = useState<{ first: number; rows: number; sortField?: string; sortOrder?: 1 | -1 | 0 | null }>({ first: 0, rows: boyut });
  const istek: SayfaIstegi = {
    page: Math.floor(durum.first / durum.rows) + 1,
    pageSize: durum.rows,
    sort: durum.sortField && durum.sortOrder ? durum.sortField : undefined,
    desc: durum.sortOrder === -1,
  };
  const sorgu = useQuery({ queryKey: [...anahtar, istek], queryFn: () => fn(istek), placeholderData: keepPreviousData });
  return {
    ...sorgu,
    basaDon: () => setDurum((d) => ({ ...d, first: 0 })),
    tablo: {
      value: sorgu.data?.items ?? [],
      lazy: true,
      paginator: true,
      first: durum.first,
      rows: durum.rows,
      totalRecords: sorgu.data?.totalCount ?? 0,
      rowsPerPageOptions: [20, 50, 100],
      onPage: (e: DataTablePageEvent) => setDurum((d) => ({ ...d, first: e.first, rows: e.rows })),
      sortField: durum.sortField,
      sortOrder: durum.sortOrder ?? undefined,
      onSort: (e: DataTableSortEvent) => setDurum((d) => ({ ...d, first: 0, sortField: e.sortField, sortOrder: e.sortOrder ?? null })),
      loading: sorgu.isFetching,
      // Başarısız istekte "kayıt yok" demek yanıltıcı olur: hata mesajı gösterilir
      emptyMessage: sorgu.isError ? `Liste alınamadı: ${hataMesaji(sorgu.error)}` : "Kayıt bulunamadı",
    },
  };
}

/** Lookup seçenekleri (5 dk önbellek). */
export function useSecenekler(kaynak: Secenekler | undefined) {
  return useQuery({
    queryKey: kaynak?.anahtar ?? ["bos-secenek"],
    queryFn: () => kaynak!.yukle(),
    enabled: !!kaynak,
    staleTime: 5 * 60_000,
  });
}

/** "/api/stok/birimler" → "/api/stok": modülün tüm sorguları bu önekle başlar. */
export function modulOneki(yol: string): string {
  return yol.split("/").slice(0, 3).join("/");
}

interface IslemSecenekleri<T> {
  /** Başarı bildirimi; false ise gösterilmez. */
  basari?: string | false;
  /** İşlem sonrası geçersiz kılınacak sorguların öneki (anahtarın ilk elemanı; ör. modülün API yolu "/api/stok"). */
  yenile?: string;
  sonra?: (sonuc: T) => void;
  /** Hata bildirimine ek olarak (ör. alan hatalarını formda göstermek için). */
  hata?: (hata: unknown) => void;
}

/**
 * Kaydet / sil / komut: bildirim ve sorgu yenileme tek yerde. Modülün tüm sorguları yenilenir (belge onayı defteri ve
 * projeksiyonları da değiştirir); olay tabanlı (outbox) güncellemeler için kısa süre sonra bir kez daha yeniler.
 */
export function useIslem<A, T>(fn: (arg: A) => Promise<T>, secenek: IslemSecenekleri<T> = {}) {
  const qc = useQueryClient();
  return useMutation({
    mutationFn: fn,
    onSuccess: (sonuc) => {
      if (secenek.basari !== false) bildir.basari(secenek.basari ?? "İşlem tamamlandı.");
      const onek = secenek.yenile;
      if (onek) {
        const yenile = () => qc.invalidateQueries({ predicate: (q) => String(q.queryKey[0]).startsWith(onek) });
        void yenile();
        setTimeout(() => void yenile(), 2500);
      }
      secenek.sonra?.(sonuc);
    },
    onError: (hata) => {
      secenek.hata?.(hata);
      bildir.hata(hata);
    },
  });
}
