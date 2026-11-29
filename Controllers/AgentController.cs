
using Microsoft.AspNetCore.Mvc;
using Oracle.ManagedDataAccess.Client;
using SmartQueueAPI.Data;
using FirebaseAdmin.Messaging;

namespace SmartQueueAPI.Controllers
{
    [ApiController]
    [Route("api/[controller]")]
    public class AgentController(OracleConnectionFactory factory) : ControllerBase
    {
        // GET: api/Agent/15/file/7
        [HttpGet("{idAgent}/file/{idService}")]
        public async Task<IActionResult> GetFile(int idAgent, int idService)
        {
            try
            {
                await using var connection = factory.CreateConnection();
                await connection.OpenAsync();

                await using var checkCommand = connection.CreateCommand();

                checkCommand.CommandText = @"
                    SELECT COUNT(*)
                    FROM AFFECTATION_AGENT
                    WHERE ID_AGENT = :agent
                    AND ID_SERVICE = :service";

                checkCommand.Parameters.Add("agent", OracleDbType.Int32).Value = idAgent;
                checkCommand.Parameters.Add("service", OracleDbType.Int32).Value = idService;

                int affectation = Convert.ToInt32(
                    await checkCommand.ExecuteScalarAsync());

                if (affectation == 0)
                {
                    return StatusCode(403, new
                    {
                        message = "Cet agent n'est pas affecté à ce service."
                    });
                }

                await using var command = connection.CreateCommand();

                command.CommandText = @"
                    SELECT ID_TICKET, NUMERO_TICKET, DATE_CREATION,
                           STATUT, ID_CLIENT, ID_SERVICE
                    FROM TICKET
                    WHERE ID_SERVICE = :service
                    AND STATUT = 'EN_ATTENTE'
                    ORDER BY DATE_CREATION, ID_TICKET";

                command.Parameters.Add("service", OracleDbType.Int32).Value = idService;

                var tickets = new List<object>();

                await using var reader = await command.ExecuteReaderAsync();

                while (await reader.ReadAsync())
                {
                    tickets.Add(new
                    {
                        idTicket = Convert.ToInt32(reader["ID_TICKET"]),
                        numeroTicket = reader["NUMERO_TICKET"].ToString(),
                        dateCreation = Convert.ToDateTime(reader["DATE_CREATION"]),
                        statut = reader["STATUT"].ToString(),
                        idClient = Convert.ToInt32(reader["ID_CLIENT"]),
                        idService = Convert.ToInt32(reader["ID_SERVICE"])
                    });
                }

                return Ok(tickets);
            }
            catch (Exception ex)
            {
                Console.WriteLine(ex.ToString());

                return StatusCode(500, new
                {
                    message = "Erreur lors de la récupération de la file."
                });
            }
        }

        // GET: api/Agent/15/services
        [HttpGet("{idAgent}/services")]
        public async Task<IActionResult> GetServicesAgent(int idAgent)
        {
            try
            {
                await using var connection = factory.CreateConnection();
                await connection.OpenAsync();

                await using var command = connection.CreateCommand();

                command.BindByName = true;

                command.CommandText = @"
                    SELECT
                        S.ID_SERVICE,
                        S.NOM,
                        S.DUREE_MOYENNE,
                        S.ID_ETABLISSEMENT,
                        E.NOM AS NOM_ETABLISSEMENT,
                        E.ADRESSE AS ADRESSE_ETABLISSEMENT
                    FROM AFFECTATION_AGENT A
                    INNER JOIN SERVICE S
                        ON S.ID_SERVICE = A.ID_SERVICE
                    INNER JOIN ETABLISSEMENT E
                        ON E.ID_ETABLISSEMENT = S.ID_ETABLISSEMENT
                    WHERE A.ID_AGENT = :agent
                    ORDER BY S.NOM";

                command.Parameters.Add("agent", OracleDbType.Int32).Value = idAgent;

                var services = new List<object>();

                await using var reader = await command.ExecuteReaderAsync();

                while (await reader.ReadAsync())
                {
                    services.Add(new
                    {
                        idService = Convert.ToInt32(reader["ID_SERVICE"]),
                        nom = reader["NOM"].ToString(),
                        dureeMoyenne = Convert.ToInt32(reader["DUREE_MOYENNE"]),
                        idEtablissement = Convert.ToInt32(reader["ID_ETABLISSEMENT"]),
                        nomEtablissement = reader["NOM_ETABLISSEMENT"].ToString(),
                        adresseEtablissement = reader["ADRESSE_ETABLISSEMENT"].ToString()
                    });
                }

                return Ok(services);
            }
            catch (Exception ex)
            {
                Console.WriteLine(ex.ToString());

                return StatusCode(500, new
                {
                    message = "Erreur lors de la récupération des services de l'agent."
                });
            }
        }

        // PUT: api/Agent/15/appeler-suivant/7
        // Appeler le prochain ticket et envoyer une notification Firebase
        [HttpPut("{idAgent}/appeler-suivant/{idService}")]
        public async Task<IActionResult> AppelerSuivant(int idAgent, int idService)
        {
            try
            {
                await using var connection = factory.CreateConnection();
                await connection.OpenAsync();

                Console.WriteLine("===== APPEL SUIVANT =====");
                Console.WriteLine($"Agent : {idAgent}, Service : {idService}");

                // 1. Vérifier l'affectation de l'agent
                await using var checkCommand = connection.CreateCommand();

                checkCommand.CommandText = @"
                    SELECT COUNT(*)
                    FROM AFFECTATION_AGENT
                    WHERE ID_AGENT = :agent
                    AND ID_SERVICE = :service";

                checkCommand.Parameters.Add("agent", OracleDbType.Int32).Value = idAgent;
                checkCommand.Parameters.Add("service", OracleDbType.Int32).Value = idService;

                if (Convert.ToInt32(await checkCommand.ExecuteScalarAsync()) == 0)
                {
                    return Forbid();
                }

                // 2. Vérifier si un ticket est déjà en cours
                await using var currentCommand = connection.CreateCommand();

                currentCommand.CommandText = @"
                    SELECT COUNT(*)
                    FROM TICKET
                    WHERE ID_SERVICE = :service
                    AND STATUT = 'EN_COURS'";

                currentCommand.Parameters.Add("service", OracleDbType.Int32).Value = idService;

                if (Convert.ToInt32(await currentCommand.ExecuteScalarAsync()) > 0)
                {
                    return Conflict(new
                    {
                        message = "Un ticket est déjà en cours pour ce service."
                    });
                }

                // 3. Sélectionner le premier ticket en attente
                await using var selectCommand = connection.CreateCommand();

                selectCommand.CommandText = @"
                    SELECT ID_TICKET, NUMERO_TICKET, ID_CLIENT
                    FROM TICKET
                    WHERE ID_TICKET = (
                        SELECT ID_TICKET
                        FROM (
                            SELECT ID_TICKET
                            FROM TICKET
                            WHERE ID_SERVICE = :service
                            AND STATUT = 'EN_ATTENTE'
                            ORDER BY DATE_CREATION, ID_TICKET
                        )
                        WHERE ROWNUM = 1
                    )
                    FOR UPDATE";

                selectCommand.Parameters.Add("service", OracleDbType.Int32).Value = idService;

                int idTicket;
                int idClient;
                string numeroTicket;

                await using (var reader = await selectCommand.ExecuteReaderAsync())
                {
                    if (!await reader.ReadAsync())
                    {
                        return NotFound(new
                        {
                            message = "Aucun ticket en attente."
                        });
                    }

                    idTicket = Convert.ToInt32(reader["ID_TICKET"]);
                    numeroTicket = reader["NUMERO_TICKET"].ToString()!;
                    idClient = Convert.ToInt32(reader["ID_CLIENT"]);
                }

                Console.WriteLine($"Ticket sélectionné : {numeroTicket}");
                Console.WriteLine($"Client ID : {idClient}");

                // 4. Passer le ticket en cours
                await using var updateCommand = connection.CreateCommand();

                updateCommand.CommandText = @"
                    UPDATE TICKET
                    SET STATUT = 'EN_COURS',
                        DATE_APPEL = SYSDATE
                    WHERE ID_TICKET = :id
                    AND STATUT = 'EN_ATTENTE'";

                updateCommand.Parameters.Add("id", OracleDbType.Int32).Value = idTicket;

                int lignes = await updateCommand.ExecuteNonQueryAsync();

                if (lignes == 0)
                {
                    return Conflict(new
                    {
                        message = "Ce ticket a déjà été traité."
                    });
                }

                Console.WriteLine("Statut du ticket mis à jour : EN_COURS");

                // 5. Récupérer le token Firebase du client
                string? tokenFcm = null;

                await using var tokenCommand = connection.CreateCommand();

                tokenCommand.BindByName = true;

                tokenCommand.CommandText = @"
                    SELECT TOKEN_FCM
                    FROM UTILISATEUR
                    WHERE ID_UTILISATEUR = :idClient
                    AND ROLE = 'CLIENT'";

                tokenCommand.Parameters.Add(
                    "idClient",
                    OracleDbType.Int32
                ).Value = idClient;

                var resultatToken = await tokenCommand.ExecuteScalarAsync();

                if (resultatToken != null && resultatToken != DBNull.Value)
                {
                    tokenFcm = resultatToken.ToString();
                }

                Console.WriteLine(
                    "DEBUG : token Firebase trouvé = " +
                    !string.IsNullOrWhiteSpace(tokenFcm));

                // 6. Envoyer la notification Firebase
                bool notificationEnvoyee = false;

                if (!string.IsNullOrWhiteSpace(tokenFcm))
                {
                    try
                    {
                        Console.WriteLine("DEBUG : début envoi Firebase");

                        var message = new FirebaseAdmin.Messaging.Message
                        {
                            Token = tokenFcm,

                            Notification = new FirebaseAdmin.Messaging.Notification
                            {
                                Title = "SmartQueue - Votre tour est arrivé !",
                                Body = $"Votre ticket {numeroTicket} est appelé. Veuillez vous présenter."
                            },

                            Data = new Dictionary<string, string>
                            {
                                ["idTicket"] = idTicket.ToString(),
                                ["numeroTicket"] = numeroTicket
                            }
                        };

                        string messageId =
                            await FirebaseMessaging.DefaultInstance.SendAsync(message);

                        notificationEnvoyee = true;

                        Console.WriteLine("DEBUG : notification envoyée avec succès");
                        Console.WriteLine("DEBUG : Firebase Message ID = " + messageId);
                    }
                    catch (Exception ex)
                    {
                        Console.WriteLine("ERREUR FIREBASE : " + ex.ToString());
                    }
                }
                else
                {
                    Console.WriteLine("ERREUR : aucun token Firebase trouvé pour ce client.");
                }

                // 7. Retourner le résultat
                return Ok(new
                {
                    message = "Ticket appelé avec succès !",
                    idTicket,
                    numeroTicket,
                    statut = "EN_COURS",
                    notificationEnvoyee
                });
            }
            catch (Exception ex)
            {
                Console.WriteLine("ERREUR APPEL TICKET : " + ex.ToString());

                return StatusCode(500, new
                {
                    message = "Erreur lors de l'appel du ticket.",
                    detail = ex.Message
                });
            }
        }

        // PUT: api/Agent/15/terminer/24
        [HttpPut("{idAgent}/terminer/{idTicket}")]
        public async Task<IActionResult> TerminerTicket(int idAgent, int idTicket)
        {
            try
            {
                await using var connection = factory.CreateConnection();
                await connection.OpenAsync();

                await using var checkCommand = connection.CreateCommand();

                checkCommand.CommandText = @"
                    SELECT COUNT(*)
                    FROM TICKET T
                    INNER JOIN AFFECTATION_AGENT A
                        ON A.ID_SERVICE = T.ID_SERVICE
                    WHERE T.ID_TICKET = :ticket
                    AND A.ID_AGENT = :agent
                    AND T.STATUT = 'EN_COURS'";

                checkCommand.Parameters.Add("ticket", OracleDbType.Int32).Value = idTicket;
                checkCommand.Parameters.Add("agent", OracleDbType.Int32).Value = idAgent;

                if (Convert.ToInt32(await checkCommand.ExecuteScalarAsync()) == 0)
                {
                    return BadRequest(new
                    {
                        message = "Ticket invalide ou non affecté à cet agent."
                    });
                }

                await using var command = connection.CreateCommand();

                command.CommandText = @"
                    UPDATE TICKET
                    SET STATUT = 'TERMINE',
                        DATE_FIN = SYSDATE
                    WHERE ID_TICKET = :id
                    AND STATUT = 'EN_COURS'";

                command.Parameters.Add("id", OracleDbType.Int32).Value = idTicket;

                int lignes = await command.ExecuteNonQueryAsync();

                if (lignes == 0)
                {
                    return Conflict(new
                    {
                        message = "Le ticket a déjà été traité."
                    });
                }

                return Ok(new
                {
                    message = "Service terminé avec succès !"
                });
            }
            catch (Exception ex)
            {
                Console.WriteLine(ex.ToString());

                return StatusCode(500, new
                {
                    message = "Erreur lors de la finalisation du ticket."
                });
            }
        }

        // GET: api/Agent/15/en-cours/7
        [HttpGet("{idAgent}/en-cours/{idService}")]
        public async Task<IActionResult> GetTicketEnCours(
            int idAgent,
            int idService)
        {
            try
            {
                await using var connection = factory.CreateConnection();
                await connection.OpenAsync();

                await using var checkCommand = connection.CreateCommand();

                checkCommand.CommandText = @"
                    SELECT COUNT(*)
                    FROM AFFECTATION_AGENT
                    WHERE ID_AGENT = :agent
                    AND ID_SERVICE = :service";

                checkCommand.Parameters.Add("agent", OracleDbType.Int32).Value = idAgent;
                checkCommand.Parameters.Add("service", OracleDbType.Int32).Value = idService;

                int affectation = Convert.ToInt32(
                    await checkCommand.ExecuteScalarAsync());

                if (affectation == 0)
                {
                    return StatusCode(403, new
                    {
                        message = "Cet agent n'est pas affecté à ce service."
                    });
                }

                await using var command = connection.CreateCommand();

                command.BindByName = true;

                command.CommandText = @"
                    SELECT
                        T.ID_TICKET,
                        T.NUMERO_TICKET,
                        T.STATUT
                    FROM TICKET T
                    WHERE T.ID_SERVICE = :service
                    AND T.STATUT = 'EN_COURS'";

                command.Parameters.Add("service", OracleDbType.Int32).Value = idService;

                await using var reader = await command.ExecuteReaderAsync();

                if (await reader.ReadAsync())
                {
                    return Ok(new
                    {
                        idTicket = Convert.ToInt32(reader["ID_TICKET"]),
                        numeroTicket = reader["NUMERO_TICKET"].ToString(),
                        statut = reader["STATUT"].ToString()
                    });
                }

                return NotFound(new
                {
                    message = "Aucun ticket en cours pour ce service."
                });
            }
            catch (Exception ex)
            {
                Console.WriteLine(ex.ToString());

                return StatusCode(500, new
                {
                    message = "Erreur lors de la récupération du ticket en cours."
                });
            }
        }

        // GET: api/Agent/15/statistiques/7
        [HttpGet("{idAgent}/statistiques/{idService}")]
        public async Task<IActionResult> GetStatistiques(
            int idAgent,
            int idService)
        {
            try
            {
                await using var connection = factory.CreateConnection();
                await connection.OpenAsync();

                await using var checkCommand = connection.CreateCommand();

                checkCommand.CommandText = @"
                    SELECT COUNT(*)
                    FROM AFFECTATION_AGENT
                    WHERE ID_AGENT = :agent
                    AND ID_SERVICE = :service";

                checkCommand.Parameters.Add(
                    "agent",
                    OracleDbType.Int32
                ).Value = idAgent;

                checkCommand.Parameters.Add(
                    "service",
                    OracleDbType.Int32
                ).Value = idService;

                int affectation = Convert.ToInt32(
                    await checkCommand.ExecuteScalarAsync());

                if (affectation == 0)
                {
                    return StatusCode(403, new
                    {
                        message = "Cet agent n'est pas affecté à ce service."
                    });
                }

                await using var command = connection.CreateCommand();

                command.CommandText = @"
                    SELECT
                        NVL(SUM(CASE
                            WHEN STATUT = 'EN_ATTENTE' THEN 1
                            ELSE 0
                        END), 0) AS EN_ATTENTE,

                        NVL(SUM(CASE
                            WHEN STATUT = 'EN_COURS' THEN 1
                            ELSE 0
                        END), 0) AS EN_COURS,

                        NVL(SUM(CASE
                            WHEN STATUT = 'TERMINE' THEN 1
                            ELSE 0
                        END), 0) AS TERMINES
                    FROM TICKET
                    WHERE ID_SERVICE = :service";

                command.Parameters.Add(
                    "service",
                    OracleDbType.Int32
                ).Value = idService;

                await using var reader = await command.ExecuteReaderAsync();

                if (await reader.ReadAsync())
                {
                    return Ok(new
                    {
                        enAttente = Convert.ToInt32(reader["EN_ATTENTE"]),
                        enCours = Convert.ToInt32(reader["EN_COURS"]),
                        termines = Convert.ToInt32(reader["TERMINES"])
                    });
                }

                return Ok(new
                {
                    enAttente = 0,
                    enCours = 0,
                    termines = 0
                });
            }
            catch (Exception ex)
            {
                Console.WriteLine(ex.ToString());

                return StatusCode(500, new
                {
                    message = "Erreur lors de la récupération des statistiques."
                });
            }
        }
    }
}
