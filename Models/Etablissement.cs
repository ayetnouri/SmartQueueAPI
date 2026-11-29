namespace SmartQueueAPI.Models
{
    public class Etablissement
    {
        public int IdEtablissement { get; set; }

        public string Nom { get; set; } = string.Empty;

        public string Type { get; set; } = string.Empty;

        public string? Adresse { get; set; }
    }
}
