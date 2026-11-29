// src/ozfw çalışma zamanının testleri (zarf, hata, sorgu dizesi, form akışı, belge durumu/komutları).
import { afterEach, describe, expect, it, vi } from "vitest";
import { fireEvent, screen, waitFor } from "@testing-library/react";
import { ayarlar } from "@/ayarlar";
import { ApiHatasi, istek, kaynak, sorguDizesi } from "./api.gen";
import { eksikZorunlular, type AlanTanimi } from "./alanlar.gen";
import { etiket, sayi, tarih } from "./bicim.gen";
import { cikisYap, girisYap, izinVar } from "./oturum.gen";
import { BelgeSayfasi, TanimSayfasi } from "./sayfalar.gen";
import { modulOneki } from "./sorgu.gen";
import { sahteApi, sayfayiCiz } from "./test.gen";

afterEach(() => {
  vi.unstubAllGlobals();
  vi.restoreAllMocks();
});

describe("api", () => {
  it("zarfın data alanını döner, token ve sorgu dizesini ekler", async () => {
    vi.spyOn(ayarlar, "token").mockReturnValue("abc");
    const istekler = sahteApi({ "/api/stok/birimler": { items: [{ id: "1" }], totalCount: 1, page: 2, pageSize: 10 } });
    const sonuc = await kaynak<{ id: string }>("/api/stok/birimler").listele({ page: 2, pageSize: 10, sort: "kod", desc: true });

    expect(sonuc.totalCount).toBe(1);
    expect(istekler[0].url).toBe("/api/stok/birimler?page=2&pageSize=10&sort=kod&desc=true");
    const basliklar = (vi.mocked(fetch).mock.calls[0][1]?.headers ?? {}) as Record<string, string>;
    expect(basliklar.Authorization).toBe("Bearer abc");
  });

  it("hatalı yanıtta ApiHatasi fırlatır (mesaj ve alan hataları)", async () => {
    vi.stubGlobal(
      "fetch",
      vi.fn(async () => new Response(JSON.stringify({ success: false, data: null, message: "Doğrulama hatası", errors: { Kod: ["Kod zorunlu."] } }), { status: 400 })),
    );
    const hata = await istek("POST", "/api/stok/birimler", {}).catch((e: unknown) => e);
    expect(hata).toBeInstanceOf(ApiHatasi);
    expect((hata as ApiHatasi).durum).toBe(400);
    expect((hata as ApiHatasi).alanlar.Kod).toEqual(["Kod zorunlu."]);
  });

  it("gövdesiz hata yanıtında durum koduna göre mesaj verir", async () => {
    vi.stubGlobal("fetch", vi.fn(async () => new Response("", { status: 409 })));
    await expect(istek("POST", "/x/1/onayla")).rejects.toThrow("uygun durumda değil");
  });

  it("sorgu dizesi boş değerleri atlar", () => {
    expect(sorguDizesi({ a: 1, b: null, c: undefined, d: "", e: "ş" })).toBe("?a=1&e=%C5%9F");
    expect(modulOneki("/api/stok/malzeme-fisleri")).toBe("/api/stok");
  });
});

describe("biçim ve izin", () => {
  it("tarih, sayı ve etiket", () => {
    expect(tarih("2026-11-29")).toBe("29.11.2026");
    expect(sayi(1234.5, 2)).toBe("1.234,5");
    expect(etiket("OnayBekliyor")).toBe("Onay bekliyor");
  });

  it("izin: boş kod serbest, * hepsi", () => {
    expect(izinVar(null, [])).toBe(true);
    expect(izinVar("stok.tanim.yazma", ["*"])).toBe(true);
    expect(izinVar("stok.tanim.yazma", ["stok.tanim.okuma"])).toBe(false);
  });

  it("zorunlu alan denetimi", () => {
    const alanlar: AlanTanimi<{ kod: string; aktif: boolean }>[] = [
      { ad: "kod", etiket: "Kod", tip: "metin", zorunlu: true },
      { ad: "aktif", etiket: "Aktif", tip: "onay", zorunlu: true },
    ];
    expect(eksikZorunlular(alanlar, { kod: "  " })).toEqual(["Kod"]);
    expect(eksikZorunlular(alanlar, { kod: "AD" })).toEqual([]);
  });
});

interface Birim {
  id: string;
  kod: string;
  aktif: boolean;
}

const birimAlanlari: AlanTanimi<Birim>[] = [
  { ad: "kod", etiket: "Kod", tip: "metin", zorunlu: true, azami: 20, siralama: "kod" },
  { ad: "aktif", etiket: "Aktif", tip: "onay", zorunlu: true, siralama: "aktif" },
];

describe("TanimSayfasi", () => {
  it("listeler; yeni kaydı zorunlu alan denetiminden sonra gövdeyle gönderir", async () => {
    const istekler = sahteApi({
      "GET /api/stok/birimler": { items: [{ id: "b1", kod: "ADET", aktif: true }], totalCount: 1, page: 1, pageSize: 20 },
      "POST /api/stok/birimler": { id: "b2", kod: "KG", aktif: false },
    });
    sayfayiCiz(
      <TanimSayfasi
        baslik="Birimler"
        oge="Birim"
        kaynak={kaynak<Birim, Birim, { kod: string; aktif: boolean }>("/api/stok/birimler")}
        alanlar={birimAlanlari}
        kolonlar={["kod", "aktif"]}
        govde={(k) => ({ kod: k.kod as string, aktif: k.aktif ?? false })}
      />,
    );

    expect(await screen.findByText("ADET")).toBeInTheDocument();
    fireEvent.click(screen.getByRole("button", { name: "Yeni birim" }));
    fireEvent.click(await screen.findByRole("button", { name: "Kaydet" }));
    expect(istekler.some((i) => i.yontem === "POST")).toBe(false);   // Kod boş

    fireEvent.change(screen.getByLabelText(/Kod/), { target: { value: "KG" } });
    fireEvent.click(screen.getByRole("button", { name: "Kaydet" }));
    await waitFor(() => expect(istekler.find((i) => i.yontem === "POST")?.govde).toEqual({ kod: "KG", aktif: false }));
  });
});

describe("BelgeSayfasi", () => {
  const sayfa = (durum: string) => {
    sahteApi({
      "GET /api/stok/fisler": { items: [{ id: "f1", numara: "MF2026000001", durum }], totalCount: 1, page: 1, pageSize: 20 },
      "GET /api/stok/fisler/f1": { id: "f1", numara: "MF2026000001", durum, aciklama: "Açılış", satirlar: [{ id: "s1", sira: 1, miktar: 5 }] },
    });
    sayfayiCiz(
      <BelgeSayfasi
        baslik="Fişler"
        oge="Fiş"
        kaynak={kaynak<{ id: string; numara: string; durum: string }, { id: string; numara: string; durum: string; aciklama: string | null; satirlar: { id: string; miktar: number }[] }>("/api/stok/fisler")}
        alanlar={[{ ad: "aciklama", etiket: "Açıklama", tip: "metin" }]}
        kolonlar={["aciklama"]}
        satirAlanlari={[{ ad: "miktar", etiket: "Miktar", tip: "sayi", zorunlu: true, ondalik: 4 }]}
        govde={(k) => k}
        durumlar={["Taslak", "Onayli", "Iptal"]}
        komutlar={[
          { ad: "onayla", etiket: "Onayla", durumlar: ["Taslak"] },
          { ad: "iptal", etiket: "İptal", durumlar: ["Taslak", "Onayli"] },
        ]}
        numarali
      />,
    );
  };

  it("başlangıç durumunda düzenlenir ve durumun komutlarını gösterir", async () => {
    sayfa("Taslak");
    fireEvent.click(await screen.findByText("MF2026000001"));
    expect(await screen.findByRole("button", { name: "Onayla" })).toBeInTheDocument();
    expect(screen.getByRole("button", { name: "Kaydet" })).toBeInTheDocument();
    expect(screen.getByRole("button", { name: "Satır ekle" })).toBeInTheDocument();
  });

  it("onaylı belge salt okunurdur; yalnızca izin verilen komut görünür", async () => {
    sayfa("Onayli");
    fireEvent.click(await screen.findByText("MF2026000001"));
    expect(await screen.findByRole("button", { name: "İptal" })).toBeInTheDocument();
    expect(screen.queryByRole("button", { name: "Onayla" })).toBeNull();
    expect(screen.queryByRole("button", { name: "Kaydet" })).toBeNull();
    expect(screen.queryByRole("button", { name: "Satır ekle" })).toBeNull();
  });
});

describe("liste filtresi ve giriş", () => {
  it("arama kutusu yazmayı bitirince ?ara= ile ister", async () => {
    const istekler = sahteApi();
    sayfayiCiz(
      <TanimSayfasi
        baslik="Birimler"
        oge="Birim"
        kaynak={kaynak<Birim, Birim, { kod: string; aktif: boolean }>("/api/stok/birimler")}
        alanlar={birimAlanlari}
        kolonlar={["kod"]}
        govde={(k) => ({ kod: k.kod as string, aktif: k.aktif ?? false })}
        arama
        filtreler={[{ ad: "aktif", etiket: "Aktif", tip: "secim", secimler: [{ label: "Evet", value: true }] }]}
      />,
    );
    fireEvent.change(await screen.findByPlaceholderText("Ara"), { target: { value: "KG" } });
    await waitFor(() => expect(istekler.some((i) => i.url.includes("ara=KG") && i.url.includes("page=1"))).toBe(true));
  });

  it("girişte token ve izinleri saklar, hatalı girişte mesaj verir, çıkışta siler", async () => {
    vi.stubGlobal(
      "fetch",
      vi.fn(async (_: string, s?: RequestInit) =>
        JSON.parse(String(s?.body)).parola === "dogru"
          ? new Response(JSON.stringify({ success: true, data: { accessToken: "tkn", izinler: ["stok.tanim.okuma"] } }), { status: 200 })
          : new Response(JSON.stringify({ success: false, data: null, message: "Kullanıcı adı ya da parola hatalı." }), { status: 401 }),
      ),
    );
    await expect(girisYap("ayse", "yanlis")).rejects.toThrow("hatalı");
    await girisYap("ayse", "dogru");
    expect(ayarlar.token()).toBe("tkn");
    expect(ayarlar.izinler()).toEqual(["stok.tanim.okuma"]);
    expect(izinVar("stok.tanim.yazma")).toBe(false);
    cikisYap();
    expect(ayarlar.token()).toBeNull();
  });
});
