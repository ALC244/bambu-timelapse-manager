FROM python:3.12-slim-bookworm
RUN apt-get update && apt-get install -y --no-install-recommends curl && rm -rf /var/lib/apt/lists/*
WORKDIR /app
COPY cleanup.py .
ENV PYTHONUNBUFFERED=1
CMD ["python", "-u", "cleanup.py"]
