/// <summary>
/// Why the tray could not be asked. Told apart because each wants a different answer: nothing
/// listening is a tray to start, a tray that took the message and has not answered may still be
/// doing it, and an answer this user's key did not sign means another tray started now could not
/// take the port either. All three read as "not running", so the launcher started a head that could
/// not bind and waited fifteen seconds to say only that nothing answered.
/// </summary>
enum TrayFault
{
    NotListening,
    NoAnswer,
    Unproven
}
