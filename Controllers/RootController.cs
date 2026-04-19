using System;
using System.Web.Http;

namespace DotNetFrameworkWindowsApp.Controllers;

[RoutePrefix("")]
public class RootController : ApiController
{
    [HttpGet]
    [Route("")]
    public IHttpActionResult GetRoot()
    {
        return Ok(new
        {
            message = "Hello World from .NET Framework on Windows Cloud Foundry!",
            timestamp = DateTime.UtcNow,
            platform = Environment.OSVersion.ToString()
        });
    }

    [HttpGet]
    [Route("health")]
    public IHttpActionResult GetHealth()
    {
        return Ok(new { status = "healthy" });
    }
}
