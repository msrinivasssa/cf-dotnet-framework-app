using System.Web.Http;

namespace DotNetFrameworkWindowsApp;

public static class WebApiConfig
{
    public static void Register(HttpConfiguration config)
    {
        config.MapHttpAttributeRoutes();
    }
}
