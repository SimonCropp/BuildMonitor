interface IProtocolClient
{
    Task<Response> Send(Message message, Cancel cancel);
}
