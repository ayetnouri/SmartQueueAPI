namespace SmartQueueAPI.Models
{
    public class Service
    {
        public int IdService { get; set; }

        public string Nom { get; set; } = string.Empty;

        public int DureeMoyenne { get; set; }

        public int IdEtablissement { get; set; }

        public string NomEtablissement { get; set; } = string.Empty;

        public string AdresseEtablissement { get; set; } = string.Empty;
    }
}