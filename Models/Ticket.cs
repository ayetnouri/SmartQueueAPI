namespace SmartQueueAPI.Models
{
    public class Ticket
    {
        public int IdTicket { get; set; }
        public string NumeroTicket { get; set; } = string.Empty;
        public DateTime DateCreation { get; set; }
        public DateTime? DateAppel { get; set; }
        public DateTime? DateFin { get; set; }
        public string Statut { get; set; } = string.Empty;
        public int IdClient { get; set; }
        public int IdService { get; set; }
    }
}