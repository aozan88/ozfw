// Uygulama düzeni: modül menüsü + içerik; oturum yoksa (geliştirme dışında) giriş sayfasına yönlendirir.
// Bu dosya bir kez üretildi ve size aittir.
import { createRootRoute, Link, Navigate, Outlet, useNavigate, useRouterState, type LinkProps } from "@tanstack/react-router";
import { Button } from "primereact/button";
import { Bildirimler } from "@/ozfw/bildirim.gen";
import { menuler } from "@/ozfw/menu.gen";
import { cikisYap, izinVar, oturumAcik } from "@/ozfw/oturum.gen";

function Duzen() {
  const yol = useRouterState({ select: (s) => s.location.pathname });
  const navigate = useNavigate();
  if (yol === "/giris")
    return (
      <>
        <Outlet />
        <Bildirimler />
      </>
    );
  if (!oturumAcik() && !import.meta.env.DEV) return <Navigate to="/giris" />;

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
        {oturumAcik() && (
          <Button
            label="Çıkış"
            icon="pi pi-sign-out"
            text
            className="mt-4"
            onClick={() => {
              cikisYap();
              void navigate({ to: "/giris" });
            }}
          />
        )}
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
