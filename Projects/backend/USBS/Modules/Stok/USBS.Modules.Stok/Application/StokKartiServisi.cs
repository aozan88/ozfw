using OzFw.Modular;

namespace USBS.Modules.Stok.Application
{
    /// <summary>
    /// StokKartiServisi için elle yazılan kurallar. Bu dosya bir kez oluşturulur, sonra sizindir; üretici dokunmaz.
    /// Örnek:
    /// <code>
    /// partial void KaydetKurallari(Guid? id, StokKartiKaydet istek, ref Error? hata)
    /// {
    ///     // if (...) hata = Error.Validation("stok.stok-karti.kural", "Açıklama");
    /// }
    /// </code>
    /// </summary>
    internal sealed partial class StokKartiServisi
    {
    }
}
