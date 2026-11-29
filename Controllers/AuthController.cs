using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Hosting;
using Oracle.ManagedDataAccess.Client;
using SmartQueueAPI.Data;
using SmartQueueAPI.Models;
using System.Net;

namespace SmartQueueAPI.Controllers
{
    [ApiController]
    [Route("api/[controller]")]
    public class AuthController : ControllerBase
    {
        private readonly OracleConnectionFactory _factory;
        private readonly PasswordHasher<Utilisateur> _passwordHasher;
        private readonly IWebHostEnvironment _environment;

        public AuthController(
            OracleConnectionFactory factory,
            IWebHostEnvironment environment)
        {
            _factory = factory;
            _passwordHasher = new PasswordHasher<Utilisateur>();
            _environment = environment;
        }

        // INSCRIPTION CLIENT
        // POST: api/Auth/inscription
        [HttpPost("inscription")]
        public async Task<IActionResult> Inscription(
            [FromBody] InscriptionRequest request)
        {
            if (string.IsNullOrWhiteSpace(request.Nom) ||
                string.IsNullOrWhiteSpace(request.Prenom) ||
                string.IsNullOrWhiteSpace(request.Email) ||
                string.IsNullOrWhiteSpace(request.MotDePasse))
            {
                return BadRequest(new
                {
                    message = "Tous les champs sont obligatoires."
                });
            }

            var utilisateur = new Utilisateur
            {
                Nom = request.Nom.Trim(),
                Prenom = request.Prenom.Trim(),
                Email = request.Email.Trim().ToLower(),
                Role = "CLIENT"
            };

            string motDePasseHash =
                _passwordHasher.HashPassword(
                    utilisateur,
                    request.MotDePasse
                );

            try
            {
                await using var connection =
                    _factory.CreateConnection();

                await connection.OpenAsync();

                await using var command =
                    connection.CreateCommand();

                command.BindByName = true;

                command.CommandText = @"
                    INSERT INTO UTILISATEUR
                    (NOM, PRENOM, EMAIL, MOT_DE_PASSE, ROLE)
                    VALUES
                    (:Nom, :Prenom, :Email, :MotDePasse, :Role)";

                command.Parameters.Add("Nom", utilisateur.Nom);
                command.Parameters.Add("Prenom", utilisateur.Prenom);
                command.Parameters.Add("Email", utilisateur.Email);
                command.Parameters.Add("MotDePasse", motDePasseHash);
                command.Parameters.Add("Role", utilisateur.Role);

                await command.ExecuteNonQueryAsync();

                return Ok(new
                {
                    message = "Inscription réussie !",
                    nom = utilisateur.Nom,
                    prenom = utilisateur.Prenom,
                    email = utilisateur.Email,
                    role = utilisateur.Role
                });
            }
            catch (OracleException ex) when (ex.Number == 1)
            {
                return Conflict(new
                {
                    message = "Cette adresse email existe déjà."
                });
            }
            catch (Exception)
            {
                return StatusCode(500, new
                {
                    message = "Une erreur est survenue lors de l'inscription."
                });
            }
        }

        // CONNEXION
        // POST: api/Auth/connexion
        [HttpPost("connexion")]
        public async Task<IActionResult> Connexion(
            [FromBody] ConnexionRequest request)
        {
            if (string.IsNullOrWhiteSpace(request.Email) ||
                string.IsNullOrWhiteSpace(request.MotDePasse))
            {
                return BadRequest(new
                {
                    message = "Email et mot de passe obligatoires."
                });
            }

            try
            {
                await using var connection =
                    _factory.CreateConnection();

                await connection.OpenAsync();

                await using var command =
                    connection.CreateCommand();

                command.BindByName = true;

                command.CommandText = @"
                    SELECT ID_UTILISATEUR, NOM, PRENOM,
                           EMAIL, MOT_DE_PASSE, ROLE
                    FROM UTILISATEUR
                    WHERE EMAIL = :Email";

                command.Parameters.Add(
                    "Email",
                    request.Email.Trim().ToLower()
                );

                await using var reader =
                    await command.ExecuteReaderAsync();

                if (!await reader.ReadAsync())
                {
                    return Unauthorized(new
                    {
                        message = "Email ou mot de passe incorrect."
                    });
                }

                var utilisateur = new Utilisateur
                {
                    IdUtilisateur = Convert.ToInt32(
                        reader["ID_UTILISATEUR"]),

                    Nom = reader["NOM"].ToString()!,
                    Prenom = reader["PRENOM"].ToString()!,
                    Email = reader["EMAIL"].ToString()!,
                    MotDePasse = reader["MOT_DE_PASSE"].ToString()!,
                    Role = reader["ROLE"].ToString()!
                };

                var resultat =
                    _passwordHasher.VerifyHashedPassword(
                        utilisateur,
                        utilisateur.MotDePasse,
                        request.MotDePasse
                    );

                if (resultat == PasswordVerificationResult.Failed)
                {
                    return Unauthorized(new
                    {
                        message = "Email ou mot de passe incorrect."
                    });
                }

                return Ok(new
                {
                    message = "Connexion réussie !",
                    idUtilisateur = utilisateur.IdUtilisateur,
                    nom = utilisateur.Nom,
                    prenom = utilisateur.Prenom,
                    email = utilisateur.Email,
                    role = utilisateur.Role
                });
            }
            catch (Exception)
            {
                return StatusCode(500, new
                {
                    message = "Une erreur est survenue lors de la connexion."
                });
            }
        }

        // ENREGISTRER LE TOKEN FIREBASE DU CLIENT
        // PUT: api/Auth/enregistrer-token
        [HttpPut("enregistrer-token")]
        public async Task<IActionResult> EnregistrerToken(
            [FromBody] EnregistrerTokenRequest request)
        {
            if (request.IdUtilisateur <= 0 ||
                string.IsNullOrWhiteSpace(request.Token))
            {
                return BadRequest(new
                {
                    message = "Identifiant ou token Firebase invalide."
                });
            }

            if (request.Token.Length > 4000)
            {
                return BadRequest(new
                {
                    message = "Le token Firebase est trop long."
                });
            }

            try
            {
                await using var connection =
                    _factory.CreateConnection();

                await connection.OpenAsync();

                await using var command =
                    connection.CreateCommand();

                command.BindByName = true;

                command.CommandText = @"
                    UPDATE UTILISATEUR
                    SET TOKEN_FCM = :Token
                    WHERE ID_UTILISATEUR = :IdUtilisateur
                    AND ROLE = 'CLIENT'";

                command.Parameters.Add(
                    "Token",
                    OracleDbType.Varchar2,
                    4000
                ).Value = request.Token;

                command.Parameters.Add(
                    "IdUtilisateur",
                    OracleDbType.Int32
                ).Value = request.IdUtilisateur;

                int lignes = await command.ExecuteNonQueryAsync();

                if (lignes == 0)
                {
                    return NotFound(new
                    {
                        message = "Client introuvable."
                    });
                }

                return Ok(new
                {
                    message = "Token Firebase enregistré avec succès."
                });
            }
            catch (Exception)
            {
                return StatusCode(500, new
                {
                    message = "Erreur lors de l'enregistrement du token Firebase."
                });
            }
        }

        // REINITIALISATION TEMPORAIRE DU MOT DE PASSE AGENT
        // POST: api/Auth/dev/reset-agent-password/4
        [HttpPost("dev/reset-agent-password/{idAgent}")]
        public async Task<IActionResult> ResetAgentPassword(
            int idAgent,
            [FromBody] ResetAgentPasswordRequest? request)
        {
            if (!_environment.IsDevelopment())
                return NotFound();

            var ip = HttpContext.Connection.RemoteIpAddress;

            bool requeteLocale =
                ip != null &&
                (IPAddress.IsLoopback(ip) ||
                 (ip.IsIPv4MappedToIPv6 &&
                  IPAddress.IsLoopback(ip.MapToIPv4())));

            if (!requeteLocale)
                return NotFound();

            if (string.IsNullOrWhiteSpace(
                request?.NouveauMotDePasse) ||
                request.NouveauMotDePasse.Length < 12)
            {
                return BadRequest(new
                {
                    message = "Le mot de passe doit contenir au moins 12 caractères."
                });
            }

            try
            {
                await using var connection =
                    _factory.CreateConnection();

                await connection.OpenAsync();

                Utilisateur? utilisateur = null;

                await using (var command =
                    connection.CreateCommand())
                {
                    command.BindByName = true;

                    command.CommandText = @"
                        SELECT ID_UTILISATEUR, NOM, PRENOM,
                               EMAIL, ROLE
                        FROM UTILISATEUR
                        WHERE ID_UTILISATEUR = :id
                        AND ROLE = 'AGENT'";

                    command.Parameters.Add(
                        "id",
                        OracleDbType.Int32
                    ).Value = idAgent;

                    await using var reader =
                        await command.ExecuteReaderAsync();

                    if (await reader.ReadAsync())
                    {
                        utilisateur = new Utilisateur
                        {
                            IdUtilisateur = Convert.ToInt32(
                                reader["ID_UTILISATEUR"]),

                            Nom = reader["NOM"].ToString()!,
                            Prenom = reader["PRENOM"].ToString()!,
                            Email = reader["EMAIL"].ToString()!,
                            Role = reader["ROLE"].ToString()!
                        };
                    }
                }

                if (utilisateur == null)
                {
                    return NotFound(new
                    {
                        message = "Agent introuvable."
                    });
                }

                string nouveauHash =
                    _passwordHasher.HashPassword(
                        utilisateur,
                        request!.NouveauMotDePasse
                    );

                await using var updateCommand =
                    connection.CreateCommand();

                updateCommand.BindByName = true;

                updateCommand.CommandText = @"
                    UPDATE UTILISATEUR
                    SET MOT_DE_PASSE = :hash
                    WHERE ID_UTILISATEUR = :id
                    AND ROLE = 'AGENT'";

                updateCommand.Parameters.Add(
                    "hash",
                    nouveauHash
                );

                updateCommand.Parameters.Add(
                    "id",
                    OracleDbType.Int32
                ).Value = idAgent;

                await updateCommand.ExecuteNonQueryAsync();

                return Ok(new
                {
                    message = "Mot de passe de l'agent réinitialisé avec succès.",
                    email = utilisateur.Email
                });
            }
            catch (Exception)
            {
                return StatusCode(500, new
                {
                    message = "Erreur lors de la réinitialisation du mot de passe."
                });
            }
        }
    }

    // MODELE POUR L'ENREGISTREMENT DU TOKEN FIREBASE
    public class EnregistrerTokenRequest
    {
        public int IdUtilisateur { get; set; }
        public string Token { get; set; } = string.Empty;
    }

    // MODELE DE LA DEMANDE DE REINITIALISATION
    public class ResetAgentPasswordRequest
    {
        public string NouveauMotDePasse { get; set; } = string.Empty;
    }
}