using Apps.Asana.Actions.Base;
using Apps.Asana.Api;
using Apps.Asana.Constants;
using Apps.Asana.Dtos;
using Apps.Asana.Dtos.Base;
using Apps.Asana.Models.Attachments.Requests;
using Apps.Asana.Models.Attachments.Responses;
using Blackbird.Applications.Sdk.Common;
using Blackbird.Applications.Sdk.Common.Actions;
using Blackbird.Applications.Sdk.Common.Invocation;
using Blackbird.Applications.Sdk.Utils.Extensions.String;
using Blackbird.Applications.SDK.Extensions.FileManagement.Interfaces;
using RestSharp;
using System.Net.Mime;

namespace Apps.Asana.Actions;

[ActionList("Attachment")]
public class AttachmentActions(InvocationContext invocationContext, IFileManagementClient fileManagementClient) 
    : AsanaActions(invocationContext)
{
    [Action("Search attachments", Description = "Search attachments on a task, project, or project brief and output their IDs and names.")]
    public async Task<GetAttachmentsResponse> ListAttachments(
        [ActionParameter] ListAttachmentsRequest input)
    {
        var endpoint = ApiEndpoints.Attachments.SetQueryParameter("parent", input.ObjectId);
        var request = new AsanaRequest(endpoint, Method.Get, Creds);

        var attachments = await Client.ExecuteWithErrorHandling<IEnumerable<AsanaEntity>>(request);

        return new()
        {
            Attachments = attachments
        };
    }

    [Action("Get attachment", Description = "Download an attachment by ID and output its file and details.")]
    public async Task<AttachmentDto> GetAttachment([ActionParameter] AttachmentRequest input)
    {
        var endpoint = $"{ApiEndpoints.Attachments}/{input.AttachmentId}";
        var request = new AsanaRequest(endpoint, Method.Get, Creds);

        var response = await Client.ExecuteWithErrorHandling<AttachmentResponse>(request);

        var contentType = MimeTypes.TryGetMimeType(response.Name, out var mimeType)
            ? mimeType
            : MediaTypeNames.Application.Octet;

        using var httpClient = new HttpClient();
        using var httpRequest = new HttpRequestMessage(HttpMethod.Get, response.DownloadUrl);

        using var httpResponse = await httpClient.SendAsync(httpRequest, HttpCompletionOption.ResponseHeadersRead);

        httpResponse.EnsureSuccessStatusCode();

        await using var netStream = await httpResponse.Content.ReadAsStreamAsync();

        var ms = new MemoryStream();
        await netStream.CopyToAsync(ms);
        ms.Position = 0;

        var uploaded = await fileManagementClient.UploadAsync(ms, contentType, response.Name);

        return new(response)
        {
            File = uploaded
        };
    }

    [Action("Delete attachment", Description = "Delete the selected attachment.")]
    public Task DeleteAttachment([ActionParameter] AttachmentRequest input)
    {
        var endpoint = $"{ApiEndpoints.Attachments}/{input.AttachmentId}";
        var request = new AsanaRequest(endpoint, Method.Delete, Creds);

        return Client.ExecuteWithErrorHandling(request);
    }

    [Action("Upload attachment", Description = "Upload a file to the specified parent and output the attachment details.")]
    public async Task<AttachmentDto> UploadAttachment(
        [ActionParameter] UploadAttachmentRequest input)
    {
        var request = new AsanaRequest(ApiEndpoints.Attachments, Method.Post, Creds);

        var file = await fileManagementClient.DownloadAsync(input.File);
        // RestSharp encodes non-ASCII file names as RFC 2047 (=?utf-8?B?...?=), which Asana does not decode,
        // so names containing e.g. "™" ended up as base64 garbage without an extension.
        request.AddFile("file", () => file, input.FileName ?? input.File.Name!,
            options: new FileParameterOptions { DisableFilenameEncoding = true });
        request.AddParameter("parent", input.ParentId);

        return await Client.ExecuteWithErrorHandling<AttachmentDto>(request);
    }
}