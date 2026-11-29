using Microsoft.AspNetCore.Mvc;
using Oracle.ManagedDataAccess.Client;
using SmartQueueAPI.Data;
using SmartQueueAPI.Models;

namespace SmartQueueAPI.Controllers
{
    [ApiController]
    [Route("api/[controller]")]
    public class EtablissementController : ControllerBase
    {
        private readonly OracleConnectionFactory _factory;

        public EtablissementController(OracleConnectionFactory factory)
        {
            _factory = factory;
        }

        [HttpGet]
        public async Task<IActionResult> GetEtablissements()
        {
            try
            {
                var etablissements = new List<Etablissement>();

                await using var connection = _factory.CreateConnection();
                await connection.OpenAsync();

                await using var command = connection.CreateCommand();

                command.CommandText = @"
                    SELECT ID_ETABLISSEMENT, NOM, TYPE, ADRESSE
                    FROM ETABLISSEMENT
                    ORDER BY NOM";

                await using var reader = await command.ExecuteReaderAsync();

                while (await reader.ReadAsync())
                {
                    etablissements.Add(new Etablissement
                    {
                        IdEtablissement = Convert.ToInt32(reader["ID_ETABLISSEMENT"]),
                        Nom = reader["NOM"].ToString()!,
                        Type = reader["TYPE"].ToString()!,
                        Adresse = reader["ADRESSE"] == DBNull.Value
                            ? null
                            : reader["ADRESSE"].ToString()
                    });
                }

                return Ok(etablissements);
            }
            catch (Exception)
            {
                return StatusCode(500, new
                {
                    message = "Erreur lors de la récupération des établissements."
                });
            }
        }
    }
}