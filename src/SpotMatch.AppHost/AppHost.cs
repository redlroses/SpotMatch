var builder = DistributedApplication.CreateBuilder(args);

var postgres = builder.AddPostgres("postgres").AddDatabase("spotmatch");
var redis = builder.AddRedis("redis");
var rabbitmq = builder.AddRabbitMQ("rabbitmq").WithManagementPlugin();
var minio = builder.AddContainer("minio", "pgsty/minio", "latest")
    .WithArgs("server", "/data", "--console-address", ":9001")
    .WithEnvironment("MINIO_ROOT_USER", "minioadmin")
    .WithEnvironment("MINIO_ROOT_PASSWORD", "minioadmin")
    .WithHttpEndpoint(port: 9000, targetPort: 9000, name: "api")
    .WithHttpEndpoint(port: 9001, targetPort: 9001, name: "console");

var api = builder.AddProject<Projects.SpotMatch_Api>("api")
    .WithReference(postgres)
    .WithReference(redis)
    .WithReference(rabbitmq)
    .WithEnvironment("Media__S3__ServiceUrl", minio.GetEndpoint("api"))
    .WithEnvironment("Media__S3__AccessKey", "minioadmin")
    .WithEnvironment("Media__S3__SecretKey", "minioadmin")
    .WithEnvironment("Media__S3__BucketName", "spotmatch-media")
    .WaitFor(postgres)
    .WaitFor(redis)
    .WaitFor(rabbitmq)
    .WaitFor(minio);

builder.AddProject<Projects.SpotMatch_Enrichment_Worker>("enrichment-worker")
    .WithReference(rabbitmq)
    .WithEnvironment("Media__S3__ServiceUrl", minio.GetEndpoint("api"))
    .WithEnvironment("Media__S3__AccessKey", "minioadmin")
    .WithEnvironment("Media__S3__SecretKey", "minioadmin")
    .WithEnvironment("Media__S3__BucketName", "spotmatch-media")
    .WaitFor(rabbitmq)
    .WaitFor(minio);

builder.AddNpmApp("web", "../web", "dev")
    .WithReference(api)
    .WaitFor(api)
    .WithHttpEndpoint(env: "PORT")
    .WithExternalHttpEndpoints();

builder.Build().Run();
