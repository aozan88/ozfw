using OzFw.Modular;

namespace USBS.Modules.Stok.Application
{
    /// <summary>
    /// MalzemeFisiServisi için elle yazılan kurallar. Bu dosya bir kez oluşturulur, sonra sizindir; üretici dokunmaz.
    /// Örnek:
    /// <code>
    /// partial void KaydetKurallari(Guid? id, MalzemeFisiKaydet istek, ref Error? hata)
    /// {
    ///     // if (...) hata = Error.Validation("stok.malzeme-fisi.kural", "Açıklama");
    /// }
    /// </code>
    /// </summary>
    internal sealed partial class MalzemeFisiServisi
    {
    }
}
