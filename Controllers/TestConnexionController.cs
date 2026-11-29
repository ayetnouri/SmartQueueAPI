using Microsoft.AspNetCore.Mvc;
using SmartQueueAPI.Data;
using Oracle.ManagedDataAccess.Client;

namespace SmartQueueAPI.Controllers
{
    [ApiController]
    [Route("api/[controller]")]
    public class TestConnexionController : ControllerBase
    {
        private readonly OracleConnectionFactory _factory;

        public TestConnexionController(OracleConnectionFactory factory)
        {
            _factory = factory;
        }

        [HttpGet]
        public async Task<IActionResult> Get()
        {
            try
            {
                await using var connection = _factory.CreateConnection();
                await connection.OpenAsync();

                await using var command = connection.CreateCommand();
                command.CommandText = "SELECT COUNT(*) FROM UTILISATEUR";

                var result = await command.ExecuteScalarAsync();

                return Ok(new
                {
                    message = "Connexion Oracle réussie !",
                    nombreUtilisateurs = Convert.ToInt32(result)
                });
            }
            catch (Exception)
            {
                return StatusCode(500, new
                {
                    message = "Échec de la connexion à Oracle."
                });
            }
        }
    }
}