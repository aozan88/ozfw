// Uygulama ayarları: API adresi, kimlik doğrulama ve izinler. Bu dosya bir kez üretildi ve size aittir.

function oku(anahtar: string): string | null {
  try {
    return globalThis.localStorage?.getItem(anahtar) ?? null;
  } catch {
    return null;
  }
}

function yaz(anahtar: string, deger: string): void {
  try {
    globalThis.localStorage?.setItem(anahtar, deger);
  } catch {
    // depolama kapalı: oturum saklanmaz
  }
}

export const ayarlar = {
  /** Boş: istekler aynı köke gider (geliştirmede Vite /api'yi backend'e yönlendirir). Üretimde VITE_API_URL. */
  apiTabanAdresi: (import.meta.env.VITE_API_URL as string | undefined) ?? "",
  /** Her isteğe "Authorization: Bearer <token>" eklenir. Kimlik modülünüzün oturumuna bağlayın. */
  token: (): string | null => oku("ozfw.token"),
  /** Geliştirme oturumu (POST /api/dev/token) ya da giriş sonrası token'ı saklar. */
  tokenKaydet: (token: string): void => yaz("ozfw.token", token),
  /** Kullanıcının izin kodları ("stok.tanim.okuma" ...); "*" hepsi. Menü ve düğmeleri gizlemek için kullanılır. */
  izinler: (): string[] => ["*"],
};
