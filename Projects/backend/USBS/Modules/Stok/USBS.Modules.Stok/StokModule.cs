namespace USBS.Modules.Stok
{
    /// <summary>
    /// Elle yazılan modül kayıtları. Bu dosya bir kez oluşturulur, sonra sizindir; üretici dokunmaz.
    /// Örnek:
    /// <code>
    /// partial void RegisterModule(IServiceCollection services, IConfiguration configuration)
    /// {
    ///     services.AddIntegrationEventHandler&lt;IrsaliyeOnaylandi, IrsaliyeOnaylandiIsleyicisi&gt;();
    /// }
    /// </code>
    /// </summary>
    public sealed partial class StokModule
    {
    }
}
