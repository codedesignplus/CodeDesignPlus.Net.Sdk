// Two types with the same name in different namespaces, like the LicenseDto of License and of Order in ms-licenses.
// SchemaIdSelector gives both a prefix.

namespace CodeDesignPlus.Net.Microservice.Commons.Test.EntryPoints.Rest.OpenApi.License.DataTransferObjects
{
    public sealed class LicenseDto
    {
        public Guid Id { get; set; }

        public string Name { get; set; }
    }
}

namespace CodeDesignPlus.Net.Microservice.Commons.Test.EntryPoints.Rest.OpenApi.Order.DataTransferObjects
{
    public sealed class LicenseDto
    {
        public Guid Id { get; set; }

        public int Seats { get; set; }
    }
}
