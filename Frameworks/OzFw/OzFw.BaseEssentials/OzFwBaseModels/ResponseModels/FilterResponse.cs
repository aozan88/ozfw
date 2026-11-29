namespace OzFwBaseModels.ResponseModels
{
    // not used
    public class FilterResponse<T> : BaseResponseDto<T>
    {
        public IQueryable<T>? Query { get; set; }
        public new int PageNumber { get; set; }
        public new long Count { get; set; }
    }
}
