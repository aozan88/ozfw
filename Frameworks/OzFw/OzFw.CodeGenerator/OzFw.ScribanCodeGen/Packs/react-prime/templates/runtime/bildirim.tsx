// Bildirimler: kökte bir kez <Bildirimler /> yerleştirilir; her yerden bildir.basari / bildir.hata.
import { useEffect, useRef } from "react";
import { Toast } from "primereact/toast";
import { ApiHatasi } from "./api.gen";

let toast: Toast | null = null;

export function Bildirimler() {
  const ref = useRef<Toast>(null);
  useEffect(() => {
    toast = ref.current;
    return () => {
      toast = null;
    };
  }, []);
  // Diyaloğun karartma katmanının üstünde kalsın (form içindeki uyarılar)
  return <Toast ref={ref} position="top-right" baseZIndex={5000} />;
}

export function hataMesaji(hata: unknown): string {
  if (hata instanceof ApiHatasi) {
    const alanlar = Object.values(hata.alanlar).flat();
    return alanlar.length ? `${hata.message} ${alanlar.join(" ")}` : hata.message;
  }
  return hata instanceof Error ? hata.message : "Beklenmeyen bir hata oluştu.";
}

export const bildir = {
  basari: (mesaj: string) => toast?.show({ severity: "success", summary: mesaj, life: 3000 }),
  uyari: (mesaj: string) => toast?.show({ severity: "warn", summary: mesaj, life: 5000 }),
  hata: (hata: unknown) => toast?.show({ severity: "error", summary: "Hata", detail: hataMesaji(hata), life: 7000 }),
};
