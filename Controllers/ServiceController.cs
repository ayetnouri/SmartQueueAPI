using Microsoft.AspNetCore.Mvc;
using Oracle.ManagedDataAccess.Client;
using SmartQueueAPI.Data;
using SmartQueueAPI.Models;

namespace SmartQueueAPI.Controllers
{
    [ApiController]
    [Route("api/[controller]")]
    public class ServiceController : ControllerBase
    {
        private readonly OracleConnectionFactory _factory;

        public ServiceController(OracleConnectionFactory factory)
        {
            _factory = factory;
        }

        // GET: api/Service/5
        [HttpGet("{idEtablissement}")]
        public async Task<IActionResult> GetServices(int idEtablissement)
        {
            try
            {
                var services = new List<Service>();

                await using var connection = _factory.CreateConnection();
                await connection.OpenAsync();

                await using var command = connection.CreateCommand();

                command.CommandText = @"
                    SELECT ID_SERVICE, NOM, DUREE_MOYENNE, ID_ETABLISSEMENT
                    FROM SERVICE
                    WHERE ID_ETABLISSEMENT = :id
                    ORDER BY NOM";

                command.Parameters.Add("id", OracleDbType.Int32).Value = idEtablissement;

                await using var reader = await command.ExecuteReaderAsync();

                while (await reader.ReadAsync())
                {
                    services.Add(new Service
                    {
                        IdService = Convert.ToInt32(reader["ID_SERVICE"]),
                        Nom = reader["NOM"].ToString()!,
                        DureeMoyenne = Convert.ToInt32(reader["DUREE_MOYENNE"]),
                        IdEtablissement = Convert.ToInt32(reader["ID_ETABLISSEMENT"])
                    });
                }

                return Ok(services);
            }
            catch (Exception)
            {
                return StatusCode(500, new
                {
                    message = "Erreur lors de la récupération des services."
                });
            }
        }
    }
}
