// Uygulama düzeni: modül menüsü + içerik. Bu dosya bir kez üretildi ve size aittir.
import { createRootRoute, Link, Outlet, type LinkProps } from "@tanstack/react-router";
import { Bildirimler } from "@/ozfw/bildirim.gen";
import { menuler } from "@/ozfw/menu.gen";
import { izinVar } from "@/ozfw/oturum.gen";

function Duzen() {
  return (
    <div className="ozfw-duzen">
      <nav className="ozfw-menu">
        <h2>
          <Link to="/">OzFw</Link>
        </h2>
        {menuler.map((m) => {
          const ogeler = m.ogeler.filter((o) => izinVar(o.izin));
          if (!ogeler.length) return null;
          return (
            <div key={m.modul}>
              <h3>{m.baslik}</h3>
              {ogeler.map((o) => (
                <Link key={o.yol} to={o.yol as LinkProps["to"]}>
                  {o.baslik}
                </Link>
              ))}
            </div>
          );
        })}
      </nav>
      <main className="ozfw-icerik">
        <Outlet />
      </main>
      <Bildirimler />
    </div>
  );
}

export const Route = createRootRoute({
  component: Duzen,
  notFoundComponent: () => (
    <div className="p-5">
      <h2>Sayfa bulunamadı</h2>
      <Link to="/">Ana sayfaya dön</Link>
    </div>
  ),
  errorComponent: ({ error }) => (
    <div className="p-5">
      <h2>Bir hata oluştu</h2>
      <p>{error instanceof Error ? error.message : String(error)}</p>
    </div>
  ),
});
