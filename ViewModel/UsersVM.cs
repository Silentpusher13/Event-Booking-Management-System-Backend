namespace EventBookingManagementSystem.ViewModel
{
    public class UsersVM
    {
        public int Id { get; set; }
        public string FullName { get; set; } = string.Empty;
        public string Email { get; set; } = string.Empty;
        public string Password {  get; set; } = string.Empty;
        public string ConfirmPassword {  get; set; } = string.Empty;
        public string usertype {  get; set; }
    }
}
