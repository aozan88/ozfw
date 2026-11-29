namespace OzFwBaseModels
{
    public class HistoryDto
    {
        public Guid Id { get; set; }
        public string Entity { get; set; } = null!;
        public string Version { get; set; } = null!;
        public string Type { get; set; } = null!;
        public string Author{ get; set; } = null!;
        public string Date{ get; set; } = null!;
        public string Changes{ get; set; } = null!;
        public string ChangeValues{ get; set; } = null!;
    }
}
