pipeline {
    agent any

    environment {
        API_NAME = 'financial-api'
        WEB_NAME = 'financial-web'
        PROJECT_LABEL = 'financial-analyzer'
        API_PORT = '5020'
        WEB_PORT = '5021'
        DOCKER_NETWORK = 'proxy_network'
        DATA_PATH = '/mnt/docker-data/Apps/FinancialAnalyzer'
        // UID/GID padrão do usuário não-root "app" na imagem oficial mcr.microsoft.com/dotnet/aspnet:8.0
        DOTNET_APP_UID = '1654'
    }

    stages {
        stage('01- Checkout') {
            steps {
                checkout scm
            }
        }

        stage('02- Build & Deploy API') {
            steps {
                script {
                    // 1. Garante que a pasta de persistência exista no Host Linux
                    sh "mkdir -p ${DATA_PATH}/Archives"

                    // 2. Build da imagem da API (inclui Financial.Analyzer.Contracts e Shared.Solution)
                    sh "docker build --no-cache -t ${API_NAME}:latest -f Dockerfile ."

                    // 3. Ajusta o dono do volume Archives para o UID 1654 (usuário não-root "app") sem depender de sudo no Jenkins
                    sh """
                        docker run --rm --user 0 \
                        -v ${DATA_PATH}/Archives:/app/Archives \
                        --entrypoint chown \
                        ${API_NAME}:latest -R ${DOTNET_APP_UID}:${DOTNET_APP_UID} /app/Archives
                    """

                    // 4. Parada e remoção segura do container anterior
                    sh "docker stop ${API_NAME} || true && docker rm ${API_NAME} || true"

                    // 5. Execução do container com volume persistente de Archives e segredos somente leitura
                    sh """
                        docker run -d \
                        --name ${API_NAME} \
                        --network ${DOCKER_NETWORK} \
                        --label "com.docker.compose.project=${env.PROJECT_LABEL}" \
                        -e ASPNETCORE_ENVIRONMENT=Production \
                        -e ConnectionSettings__BindPort=${API_PORT} \
                        -p ${API_PORT}:${API_PORT} \
                        -v ${DATA_PATH}/Archives:/app/Archives \
                        -v ${DATA_PATH}/appsettings.Secrets.json:/app/appsettings.Secrets.json:ro \
                        --restart unless-stopped \
                        ${API_NAME}:latest
                    """
                }
            }
        }

        stage('03- Build & Deploy Web') {
            steps {
                script {
                    // 1. Build da imagem do Frontend Blazor
                    sh "docker build --no-cache -t ${WEB_NAME}:latest -f Dockerfile.web ."

                    // 2. Parada e remoção segura do container anterior
                    sh "docker stop ${WEB_NAME} || true && docker rm ${WEB_NAME} || true"

                    // 3. Execução do container Web apontando para a API pelo DNS interno da rede Docker
                    sh """
                        docker run -d \
                        --name ${WEB_NAME} \
                        --network ${DOCKER_NETWORK} \
                        --label "com.docker.compose.project=${env.PROJECT_LABEL}" \
                        -e ASPNETCORE_ENVIRONMENT=Production \
                        -e ConnectionSettings__ApiBaseAddress=http://${API_NAME}:${API_PORT} \
                        -e ConnectionSettings__BindPort=${WEB_PORT} \
                        -p ${WEB_PORT}:${WEB_PORT} \
                        --restart unless-stopped \
                        ${WEB_NAME}:latest
                    """
                }
            }
        }
    }

    post {
        always {
            cleanWs()
        }
        success {
            echo "Deploy da stack Financial Analyzer realizado com sucesso."
        }
        failure {
            echo "Falha no deploy da esteira Jenkins. Verifique os logs do Docker."
        }
    }
}
