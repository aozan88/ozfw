// Modül menüleri: her modülün src/moduller/<modül>/menu.gen.ts dosyası derleme anında toplanır (modül ekleyince kendiliğinden görünür).
export interface MenuOgesi {
  baslik: string;
  yol: string;
  izin?: string | null;
}

export interface ModulMenusu {
  modul: string;
  baslik: string;
  ogeler: MenuOgesi[];
}

const dosyalar = import.meta.glob<{ menu: ModulMenusu }>("../moduller/*/menu.gen.ts", { eager: true });

export const menuler: ModulMenusu[] = Object.values(dosyalar)
  .map((d) => d.menu)
  .sort((a, b) => a.baslik.localeCompare(b.baslik, "tr-TR"));
