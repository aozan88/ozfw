// Giriş sayfası: kullanıcı adı + parola (ayarlar.girisAdresi); geliştirmede "Geliştirici olarak devam et".
import { useState, type FormEvent } from "react";
import { Button } from "primereact/button";
import { InputText } from "primereact/inputtext";
import { Password } from "primereact/password";
import { gelistirmeOturumu, girisYap } from "./oturum.gen";

export function GirisSayfasi({ sonra, baslik = "Giriş" }: { sonra: () => void; baslik?: string }) {
  const [kullaniciAdi, setKullaniciAdi] = useState("");
  const [parola, setParola] = useState("");
  const [hata, setHata] = useState<string | null>(null);
  const [bekliyor, setBekliyor] = useState(false);

  const gonder = async (e: FormEvent) => {
    e.preventDefault();
    setBekliyor(true);
    setHata(null);
    try {
      await girisYap(kullaniciAdi, parola);
      sonra();
    } catch (h) {
      setHata(h instanceof Error ? h.message : "Giriş yapılamadı.");
    } finally {
      setBekliyor(false);
    }
  };

  const gelistirici = async () => {
    if (await gelistirmeOturumu(true)) sonra();
    else setHata("Geliştirme token'ı alınamadı (host Development ortamında mı?).");
  };

  return (
    <div className="ozfw-giris">
      <form onSubmit={(e) => void gonder(e)} className="surface-card border-round shadow-2 p-4">
        <h1>{baslik}</h1>
        <label className="ozfw-alan">
          <span>Kullanıcı adı</span>
          <InputText value={kullaniciAdi} onChange={(e) => setKullaniciAdi(e.target.value)} autoFocus autoComplete="username" className="w-full" />
        </label>
        <label className="ozfw-alan">
          <span>Parola</span>
          <Password value={parola} onChange={(e) => setParola(e.target.value)} feedback={false} toggleMask autoComplete="current-password" className="w-full" inputClassName="w-full" />
        </label>
        {hata && <small className="text-red-500">{hata}</small>}
        <Button type="submit" label="Giriş" icon="pi pi-sign-in" loading={bekliyor} disabled={!kullaniciAdi || !parola} className="w-full mt-2" />
        {import.meta.env.DEV && <Button type="button" label="Geliştirici olarak devam et" text className="w-full mt-2" onClick={() => void gelistirici()} />}
      </form>
    </div>
  );
}
