// Uygulama ayarları: API adresi, kimlik doğrulama ve izinler. Bu dosya bir kez üretildi ve size aittir.

function oku(anahtar: string): string | null {
  try {
    return globalThis.localStorage?.getItem(anahtar) ?? null;
  } catch {
    return null;
  }
}

function yaz(anahtar: string, deger: string | null): void {
  try {
    if (deger === null) globalThis.localStorage?.removeItem(anahtar);
    else globalThis.localStorage?.setItem(anahtar, deger);
  } catch {
    // depolama kapalı: oturum saklanmaz
  }
}

export const ayarlar = {
  /** Boş: istekler aynı köke gider (geliştirmede Vite /api'yi backend'e yönlendirir). Üretimde VITE_API_URL. */
  apiTabanAdresi: (import.meta.env.VITE_API_URL as string | undefined) ?? "",
  /** Giriş ucu: OzFw.Modular yapılandırma kimliği (POST /api/auth/giris) ya da kendi kimlik modülünüz. */
  girisAdresi: "/api/auth/giris",
  /** Her isteğe "Authorization: Bearer <token>" eklenir. */
  token: (): string | null => oku("ozfw.token"),
  /** Giriş (ya da geliştirme oturumu) sonrası token'ı saklar. */
  tokenKaydet: (token: string): void => yaz("ozfw.token", token),
  /** Kullanıcının izin kodları ("stok.tanim.okuma" ...); girişte gelir, yoksa "*" (geliştirme). Menü ve düğmeleri gizler. */
  izinler: (): string[] => oku("ozfw.izinler")?.split(",").filter(Boolean) ?? ["*"],
  izinleriKaydet: (izinler: string[]): void => yaz("ozfw.izinler", izinler.join(",")),
  oturumuKapat: (): void => {
    yaz("ozfw.token", null);
    yaz("ozfw.izinler", null);
  },
};
