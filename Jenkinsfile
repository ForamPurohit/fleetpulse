// Declarative pipeline: build, test, scan, containerise, push.
// Required Jenkins credentials: "registry-creds" (username/password for your container registry).
pipeline {
  agent any
  environment {
    REGISTRY = 'ghcr.io/your-github-user'
    TAG = "${env.GIT_COMMIT?.take(7) ?: 'local'}"
  }
  options { timestamps(); timeout(time: 30, unit: 'MINUTES') }

  stages {
    stage('Backend: restore & test') {
      agent { docker { image 'mcr.microsoft.com/dotnet/sdk:8.0'; reuseNode true } }
      steps {
        dir('backend') {
          sh 'dotnet restore FleetPulse.sln'
          sh 'dotnet build FleetPulse.sln -c Release --no-restore'
          sh 'dotnet test tests/FleetPulse.Tests -c Release --no-build --logger "trx;LogFileName=unit.trx" --collect:"XPlat Code Coverage"'
        }
      }
      post { always { archiveArtifacts artifacts: 'backend/**/TestResults/**', allowEmptyArchive: true } }
    }

    stage('Backend: integration tests') {
      // Testcontainers starts PostgreSQL/Redis/RabbitMQ as sibling containers through the host's Docker socket.
      agent {
        docker {
          image 'mcr.microsoft.com/dotnet/sdk:8.0'
          args '-v /var/run/docker.sock:/var/run/docker.sock --add-host=host.docker.internal:host-gateway'
          reuseNode true
        }
      }
      environment { TESTCONTAINERS_HOST_OVERRIDE = 'host.docker.internal' }
      steps {
        dir('backend') {
          sh 'dotnet test tests/FleetPulse.IntegrationTests -c Release --logger "trx;LogFileName=integration.trx"'
        }
      }
      post { always { archiveArtifacts artifacts: 'backend/**/TestResults/**', allowEmptyArchive: true } }
    }

    stage('Frontend: test & build') {
      agent { docker { image 'node:20-alpine'; reuseNode true } }
      steps {
        dir('frontend') {
          sh 'npm ci'
          sh 'npm test -- --ci --coverage'
          sh 'npx ng build --configuration production'
        }
      }
    }

    stage('Dependency audit') {
      parallel {
        stage('NuGet') {
          agent { docker { image 'mcr.microsoft.com/dotnet/sdk:8.0'; reuseNode true } }
          steps { dir('backend') { sh 'dotnet list FleetPulse.sln package --vulnerable --include-transitive' } }
        }
        stage('npm') {
          agent { docker { image 'node:20-alpine'; reuseNode true } }
          steps { dir('frontend') { sh 'npm audit --audit-level=high || true' } }
        }
      }
    }

    stage('Docker images') {
      when { branch 'main' }
      steps {
        sh "docker build -t ${REGISTRY}/fleetpulse-api:${TAG} -f backend/src/FleetPulse.Api/Dockerfile backend"
        sh "docker build -t ${REGISTRY}/fleetpulse-simulator:${TAG} -f backend/src/FleetPulse.Simulator/Dockerfile backend"
        sh "docker build -t ${REGISTRY}/fleetpulse-web:${TAG} frontend"
      }
    }

    stage('Push') {
      when { branch 'main' }
      steps {
        withCredentials([usernamePassword(credentialsId: 'registry-creds', usernameVariable: 'U', passwordVariable: 'P')]) {
          sh 'echo "$P" | docker login ghcr.io -u "$U" --password-stdin'
          sh "docker push ${REGISTRY}/fleetpulse-api:${TAG}"
          sh "docker push ${REGISTRY}/fleetpulse-simulator:${TAG}"
          sh "docker push ${REGISTRY}/fleetpulse-web:${TAG}"
        }
      }
    }
  }
}
