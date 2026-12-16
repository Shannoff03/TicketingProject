using ClientRequestTracker.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace ClientRequestTracker.Controllers
{
    [AllowAnonymous]
    public class HomeController : Controller
    {
        public IActionResult Index()
        {
            // Clients have their own start page.
            if (User.IsInRole(Roles.Client)) return RedirectToAction("Index", "Portal");
            return View();
        }
    }
}
