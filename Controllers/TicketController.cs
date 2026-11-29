using Microsoft.AspNetCore.Mvc;
using Oracle.ManagedDataAccess.Client;
using SmartQueueAPI.Data;
using SmartQueueAPI.Models;

namespace SmartQueueAPI.Controllers
{
    [ApiController]
    [Route("api/[controller]")]
    public class TicketController : ControllerBase
    {
        private readonly OracleConnectionFactory _factory;

        public TicketController(OracleConnectionFactory factory)
        {
            _factory = factory;
        }

        // POST: api/Ticket
        [HttpPost]
        public async Task<IActionResult> PrendreTicket(
            [FromQuery] int idClient,
            [FromQuery] int idService)
        {
            try
            {
                await using var connection = _factory.CreateConnection();
                await connection.OpenAsync();

                // Vérifier que le service existe
                await using var checkCommand = connection.CreateCommand();
                checkCommand.CommandText =
                    "SELECT COUNT(*) FROM SERVICE WHERE ID_SERVICE = :id";
                checkCommand.Parameters.Add("id", OracleDbType.Int32).Value = idService;

                int serviceExiste = Convert.ToInt32(
                    await checkCommand.ExecuteScalarAsync());

                if (serviceExiste == 0)
                    return NotFound(new { message = "Service introuvable." });

                // Vérifier que le client existe et possède le rôle CLIENT
                await using var clientCommand = connection.CreateCommand();
                clientCommand.CommandText = @"
                    SELECT COUNT(*) FROM UTILISATEUR
                    WHERE ID_UTILISATEUR = :id AND ROLE = 'CLIENT'";
                clientCommand.Parameters.Add("id", OracleDbType.Int32).Value = idClient;

                int clientExiste = Convert.ToInt32(
                    await clientCommand.ExecuteScalarAsync());

                if (clientExiste == 0)
                    return BadRequest(new { message = "Client invalide." });

                // Vérifier si le client possède déjà un ticket actif pour ce service
                await using var duplicateCommand = connection.CreateCommand();
                duplicateCommand.CommandText = @"
                    SELECT COUNT(*) FROM TICKET
                    WHERE ID_CLIENT = :client
                    AND ID_SERVICE = :service
                    AND STATUT IN ('EN_ATTENTE', 'EN_COURS')";

                duplicateCommand.Parameters.Add("client", OracleDbType.Int32).Value = idClient;
                duplicateCommand.Parameters.Add("service", OracleDbType.Int32).Value = idService;

                int ticketActif = Convert.ToInt32(
                    await duplicateCommand.ExecuteScalarAsync());

                if (ticketActif > 0)
                    return Conflict(new { message = "Vous avez déjà un ticket actif pour ce service." });

                // Créer le ticket
                await using var insertCommand = connection.CreateCommand();
                insertCommand.CommandText = @"
                    INSERT INTO TICKET
                    (ID_CLIENT, ID_SERVICE, STATUT)
                    VALUES (:client, :service, 'EN_ATTENTE')
                    RETURNING ID_TICKET, NUMERO_TICKET, DATE_CREATION
                    INTO :idTicket, :numero, :dateCreation";

                insertCommand.Parameters.Add("client", OracleDbType.Int32).Value = idClient;
                insertCommand.Parameters.Add("service", OracleDbType.Int32).Value = idService;

                var idParam = new OracleParameter("idTicket", OracleDbType.Int32)
                {
                    Direction = System.Data.ParameterDirection.Output
                };

                var numeroParam = new OracleParameter("numero", OracleDbType.Varchar2, 15)
                {
                    Direction = System.Data.ParameterDirection.Output
                };

                var dateParam = new OracleParameter("dateCreation", OracleDbType.Date)
                {
                    Direction = System.Data.ParameterDirection.Output
                };

                insertCommand.Parameters.Add(idParam);
                insertCommand.Parameters.Add(numeroParam);
                insertCommand.Parameters.Add(dateParam);

                await insertCommand.ExecuteNonQueryAsync();

                return Ok(new
                {
                    message = "Ticket créé avec succès !",
                    idTicket = Convert.ToInt32(idParam.Value.ToString()),
                    numeroTicket = numeroParam.Value.ToString(),
                    dateCreation = Convert.ToDateTime(dateParam.Value.ToString()),
                    statut = "EN_ATTENTE"
                });
            }
            catch (Exception)
            {
                return StatusCode(500, new
                {
                    message = "Erreur lors de la création du ticket."
                });
            }
        }

        // GET: api/Ticket/client/1
        [HttpGet("client/{idClient}")]
        public async Task<IActionResult> GetTicketsClient(int idClient)
        {
            try
            {
                var tickets = new List<Ticket>();

                await using var connection = _factory.CreateConnection();
                await connection.OpenAsync();

                await using var command = connection.CreateCommand();

                command.CommandText = @"
                    SELECT ID_TICKET, NUMERO_TICKET, DATE_CREATION,
                           DATE_APPEL, DATE_FIN, STATUT, ID_CLIENT, ID_SERVICE
                    FROM TICKET
                    WHERE ID_CLIENT = :id
                    ORDER BY DATE_CREATION DESC";

                command.Parameters.Add("id", OracleDbType.Int32).Value = idClient;

                await using var reader = await command.ExecuteReaderAsync();

                while (await reader.ReadAsync())
                {
                    tickets.Add(new Ticket
                    {
                        IdTicket = Convert.ToInt32(reader["ID_TICKET"]),
                        NumeroTicket = reader["NUMERO_TICKET"].ToString()!,
                        DateCreation = Convert.ToDateTime(reader["DATE_CREATION"]),
                        DateAppel = reader["DATE_APPEL"] == DBNull.Value
                            ? null : Convert.ToDateTime(reader["DATE_APPEL"]),
                        DateFin = reader["DATE_FIN"] == DBNull.Value
                            ? null : Convert.ToDateTime(reader["DATE_FIN"]),
                        Statut = reader["STATUT"].ToString()!,
                        IdClient = Convert.ToInt32(reader["ID_CLIENT"]),
                        IdService = Convert.ToInt32(reader["ID_SERVICE"])
                    });
                }

                return Ok(tickets);
            }
            catch (Exception)
            {
                return StatusCode(500, new
                {
                    message = "Erreur lors de la récupération des tickets."
                });
            }
        }

        // PUT: api/Ticket/annuler/1
        [HttpPut("annuler/{idTicket}")]
        public async Task<IActionResult> AnnulerTicket(int idTicket)
        {
            try
            {
                await using var connection = _factory.CreateConnection();
                await connection.OpenAsync();

                await using var command = connection.CreateCommand();

                command.CommandText = @"
                    UPDATE TICKET
                    SET STATUT = 'ANNULE',
                        DATE_FIN = SYSDATE
                    WHERE ID_TICKET = :id
                    AND STATUT = 'EN_ATTENTE'";

                command.Parameters.Add("id", OracleDbType.Int32).Value = idTicket;

                int lignes = await command.ExecuteNonQueryAsync();

                if (lignes == 0)
                    return BadRequest(new
                    {
                        message = "Ticket introuvable ou impossible à annuler."
                    });

                return Ok(new { message = "Ticket annulé avec succès !" });
            }
            catch (Exception)
            {
                return StatusCode(500, new
                {
                    message = "Erreur lors de l'annulation du ticket."
                });
            }
        }// GET: api/Ticket/suivi/1
        [HttpGet("suivi/{idTicket}")]
        public async Task<IActionResult> GetSuiviTicket(int idTicket)
        {
            try
            {
                await using var connection = _factory.CreateConnection();
                await connection.OpenAsync();

                await using var command = connection.CreateCommand();

                command.BindByName = true;

                command.CommandText = @"
            SELECT
                t.ID_TICKET,
                t.NUMERO_TICKET,
                t.STATUT,
                t.ID_SERVICE,
                s.DUREE_MOYENNE,

                CASE
                    WHEN t.STATUT = 'EN_ATTENTE' THEN
                        (
                            SELECT COUNT(*)
                            FROM TICKET t2
                            WHERE t2.ID_SERVICE = t.ID_SERVICE
                            AND t2.ID_TICKET <> t.ID_TICKET
                            AND (
                                t2.STATUT = 'EN_COURS'
                                OR (
                                    t2.STATUT = 'EN_ATTENTE'
                                    AND (
                                        t2.DATE_CREATION < t.DATE_CREATION
                                        OR (
                                            t2.DATE_CREATION = t.DATE_CREATION
                                            AND t2.ID_TICKET < t.ID_TICKET
                                        )
                                    )
                                )
                            )
                        )
                    ELSE 0
                END AS PERSONNES_DEVANT

            FROM TICKET t
            INNER JOIN SERVICE s
                ON s.ID_SERVICE = t.ID_SERVICE

            WHERE t.ID_TICKET = :idTicket";

                command.Parameters.Add(
                    "idTicket",
                    OracleDbType.Int32
                ).Value = idTicket;

                await using var reader = await command.ExecuteReaderAsync();

                if (!await reader.ReadAsync())
                {
                    return NotFound(new
                    {
                        message = "Ticket introuvable."
                    });
                }

                int id = Convert.ToInt32(reader["ID_TICKET"]);

                string numero = reader["NUMERO_TICKET"].ToString()!;

                string statut = reader["STATUT"].ToString()!;

                int idService = Convert.ToInt32(reader["ID_SERVICE"]);

                int dureeMoyenne = Convert.ToInt32(reader["DUREE_MOYENNE"]);

                int personnesDevant = Convert.ToInt32(
                    reader["PERSONNES_DEVANT"]
                );

                int? position = statut == "EN_ATTENTE"
                    ? personnesDevant + 1
                    : statut == "EN_COURS" ? 1 : null;

                int tempsAttente = statut == "EN_ATTENTE"
                    ? personnesDevant * dureeMoyenne
                    : 0;

                return Ok(new
                {
                    idTicket = id,
                    numeroTicket = numero,
                    statut = statut,
                    idService = idService,
                    personnesDevant = personnesDevant,
                    position = position,
                    dureeMoyenne = dureeMoyenne,
                    tempsAttenteEstimeMinutes = tempsAttente
                });
            }
            catch (Exception)
            {
                return StatusCode(500, new
                {
                    message = "Erreur lors du suivi du ticket."
                });
            }
        }
    }
}