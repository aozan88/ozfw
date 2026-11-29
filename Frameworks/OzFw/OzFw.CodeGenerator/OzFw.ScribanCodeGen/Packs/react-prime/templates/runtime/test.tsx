// Test yardımcıları: sahte API (fetch) ve sağlayıcılarla çizim. Üretilen sayfa testleri ve kendi testleriniz kullanır.
import type { ReactNode } from "react";
import { vi } from "vitest";
import { render } from "@testing-library/react";
import { QueryClientProvider } from "@tanstack/react-query";
import { PrimeReactProvider } from "primereact/api";
import { Bildirimler } from "./bildirim.gen";
import { yeniQueryClient } from "./sorgu.gen";

export interface SahteIstek {
  yontem: string;
  url: string;
  govde: unknown;
}

/**
 * fetch'i sahteler: `yanitlar` URL yolu (sorgu dizesi hariç) → zarfın data'sı. Eşleşmeyen GET'ler boş sayfa döner.
 * Yapılan istekler dönen dizide birikir.
 */
export function sahteApi(yanitlar: Record<string, unknown> = {}): SahteIstek[] {
  const istekler: SahteIstek[] = [];
  vi.stubGlobal(
    "fetch",
    vi.fn(async (adres: string, secenek?: RequestInit) => {
      const yol = adres.split("?")[0];
      const yontem = secenek?.method ?? "GET";
      istekler.push({ yontem, url: adres, govde: secenek?.body ? JSON.parse(String(secenek.body)) : undefined });
      const anahtar = `${yontem} ${yol}`;
      const data = anahtar in yanitlar ? yanitlar[anahtar] : yol in yanitlar ? yanitlar[yol] : yontem === "GET" ? { items: [], totalCount: 0, page: 1, pageSize: 20 } : null;
      return new Response(JSON.stringify({ success: true, data, message: null }), { status: 200, headers: { "Content-Type": "application/json" } });
    }),
  );
  return istekler;
}

export function sayfayiCiz(icerik: ReactNode) {
  const client = yeniQueryClient();
  return render(
    <PrimeReactProvider>
      <QueryClientProvider client={client}>
        <Bildirimler />
        {icerik}
      </QueryClientProvider>
    </PrimeReactProvider>,
  );
}
