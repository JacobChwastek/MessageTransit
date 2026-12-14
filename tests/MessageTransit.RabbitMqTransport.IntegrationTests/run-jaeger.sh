# Local OTLP backend for the explicit OpenTelemetry specs. Jaeger v2 receives OTLP on 4317 (gRPC)
# and 4318 (HTTP), the default OtlpExporter endpoints, and shows the traces at http://localhost:16686.
docker run -d --name jaeger \
            -p 127.0.0.1:4317:4317 \
            -p 127.0.0.1:4318:4318 \
            -p 127.0.0.1:16686:16686 \
            jaegertracing/jaeger:2.22.0
