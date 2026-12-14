using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace ClientRequestTracker.Controllers
{
    [AllowAnonymous]
    public class ErrorController : Controller
    {
        [Route("Error/{statusCode:int}")]
        public IActionResult StatusCodeHandler(int statusCode)
        {
            ViewBag.StatusCode = statusCode;
            ViewBag.Message = statusCode switch
            {
                404 => "The requested page or ticket could not be found.",
                403 => "You do not have permission to view or modify this resource.",
                429 => "Too many requests. Please slow down and try again.",
                _ => "An unexpected error occurred while processing your request."
            };
            return View("Error");
        }

        [Route("Error")]
        public IActionResult Error()
        {
            ViewBag.StatusCode = 500;
            ViewBag.Message = "An unhandled server error occurred. Please contact the administrator.";
            return View();
        }
    }
}
