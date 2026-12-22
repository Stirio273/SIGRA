-- Extension réservée pour l'usage futur de l'assistant IA (RAG post-MVP)
CREATE EXTENSION IF NOT EXISTS vector;

-- Extension pour la recherche plein texte non-accentuée (utile en français)
CREATE EXTENSION IF NOT EXISTS unaccent;

-- ============================================================================
-- BLOC 1 : UTILISATEURS & RÔLES
-- ============================================================================

CREATE TABLE roles (
    id_role         SERIAL PRIMARY KEY,
    libelle         VARCHAR(50) NOT NULL UNIQUE
);

CREATE TABLE utilisateurs (
    id_utilisateur      SERIAL PRIMARY KEY,
    identifiant_ad      VARCHAR(100) NOT NULL UNIQUE,
    nom                 VARCHAR(100) NOT NULL,
    prenom              VARCHAR(100) NOT NULL,
    email               VARCHAR(255) NOT NULL UNIQUE,
    mot_de_passe_hash   VARCHAR(255) NOT NULL,
    actif               BOOLEAN NOT NULL DEFAULT TRUE,
    date_desactivation  TIMESTAMPTZ,
    date_synchronisation TIMESTAMPTZ NOT NULL DEFAULT now(),
    user_guid           UUID NOT NULL DEFAULT gen_random_uuid(),
    id_role             INTEGER NOT NULL REFERENCES roles(id_role),
    CONSTRAINT chk_date_desactivation_coherente
        CHECK (
            (actif = TRUE AND date_desactivation IS NULL)
            OR (actif = FALSE)
        )
);

CREATE UNIQUE INDEX idx_utilisateur_user_guid ON utilisateurs(user_guid);

CREATE INDEX idx_utilisateur_role ON utilisateurs(id_role);
CREATE INDEX idx_utilisateur_actif ON utilisateurs(actif);

-- ============================================================================
-- BLOC 2 : APPLICATION, CLASSE DE SERVICE & CRITICITÉ
-- ============================================================================


CREATE TABLE criticites (
    id_criticite    SERIAL PRIMARY KEY,
    libelle         VARCHAR(50) NOT NULL UNIQUE,
    ordre           INTEGER NOT NULL UNIQUE
);

CREATE TABLE classes_service (
    id_cs           SERIAL PRIMARY KEY,
    code            VARCHAR(20) NOT NULL UNIQUE,
    libelle         VARCHAR(100),
    duree_sla           NUMERIC(6,2) NOT NULL CHECK (duree_sla > 0),
    id_criticite        INTEGER NOT NULL REFERENCES criticites(id_criticite),
    duree_sla_reouverture   NUMERIC(6,2) NOT NULL CHECK (duree_sla_reouverture > 0)
);

CREATE TABLE applications (
    id_application              SERIAL PRIMARY KEY,
    libelle                     VARCHAR(150) NOT NULL,
    est_developpe_interne       BOOLEAN NOT NULL DEFAULT FALSE,
    actif                       BOOLEAN NOT NULL DEFAULT TRUE,
    id_cs                       INTEGER NOT NULL REFERENCES classes_service(id_cs)
);

CREATE INDEX idx_application_cs ON applications(id_cs);
CREATE INDEX idx_application_actif ON applications(actif);

-- CREATE TABLE types_demande (
--     id_type_demande SERIAL PRIMARY KEY,
--     libelle         VARCHAR(50) NOT NULL UNIQUE
-- );

CREATE TABLE regles_criticite (
    id_regle_criticite  SERIAL PRIMARY KEY,
    id_cs               INTEGER NOT NULL REFERENCES classes_service(id_cs),
    -- id_type_demande     INTEGER NOT NULL REFERENCES types_demande(id_type_demande),
    id_criticite        INTEGER NOT NULL REFERENCES criticites(id_criticite),
    UNIQUE (id_cs)
);

-- ============================================================================
-- BLOC 3 : TICKET & CYCLE DE VIE
-- ============================================================================

CREATE TABLE statuts (
    id_statut       SERIAL PRIMARY KEY,
    libelle         VARCHAR(50) NOT NULL UNIQUE,
    est_defaut      BOOLEAN NOT NULL DEFAULT FALSE
);

CREATE UNIQUE INDEX uq_statut_defaut
    ON statuts(est_defaut)
    WHERE est_defaut = TRUE;

-- CREATE TABLE transitions_autorisees (
--     id_statut_origine       INTEGER NOT NULL REFERENCES statuts(id_statut),
--     id_statut_destination   INTEGER NOT NULL REFERENCES statuts(id_statut),
--     PRIMARY KEY (id_statut_origine, id_statut_destination),
--     CONSTRAINT chk_transition_differente
--         CHECK (id_statut_origine <> id_statut_destination)
-- );

CREATE SEQUENCE seq_tickets_numero_ticket START 1 INCREMENT 1;

CREATE TABLE tickets (
    id_ticket                       SERIAL PRIMARY KEY,
    numero_ticket                   VARCHAR(30) NOT NULL UNIQUE,
    date_creation                   TIMESTAMPTZ NOT NULL DEFAULT now(),
    id_application                  INTEGER REFERENCES applications(id_application),
    -- id_type_demande          INTEGER REFERENCES types_demande(id_type_demande),
    id_criticite                    INTEGER REFERENCES criticites(id_criticite),
    id_statut                       INTEGER NOT NULL REFERENCES statuts(id_statut),
    id_technicien_assigne           INTEGER REFERENCES utilisateurs(id_utilisateur),
    demandeur_email                 VARCHAR(255) NOT NULL,
    demandeur_direction             VARCHAR(150) NOT NULL,
    date_cloture                    TIMESTAMPTZ,
    duree_sla                       NUMERIC(6,2) NOT NULL,
    deadline_resolution             TIMESTAMPTZ,
    date_changement_statut          TIMESTAMPTZ,
    cause_racine_identifie          VARCHAR(30),
    exclure_connaissances_IA        BOOLEAN NOT NULL DEFAULT true,
    description_embedding           VECTOR(1024),
    nombre_recurrence               INTEGER,
    id_ticket_lie_meme_cas          INTEGER REFERENCES tickets(id_ticket),

    CONSTRAINT chk_date_cloture_coherente
        CHECK (date_cloture IS NULL OR date_cloture >= date_creation)
);

-- Index sur les colonnes les plus filtrées au tableau de bord
CREATE INDEX idx_ticket_statut ON tickets(id_statut);
CREATE INDEX idx_ticket_technicien_assigne ON tickets(id_technicien_assigne);
CREATE INDEX idx_ticket_application ON tickets(id_application);
CREATE INDEX idx_ticket_criticite ON tickets(id_criticite);
CREATE INDEX idx_ticket_date_creation ON tickets(date_creation);
CREATE INDEX idx_tickets_id_ticket_lie_meme_cas
    ON tickets(id_ticket_lie_meme_cas);
CREATE INDEX idx_tickets_description_embedding
    ON tickets USING ivfflat (description_embedding vector_cosine_ops)
    WITH (lists = 100);
CREATE INDEX idx_tickets_exclure_connaissances_IA
    ON tickets(exclure_connaissances_IA)
    WHERE exclure_connaissances_IA = TRUE;
CREATE INDEX idx_tickets_cause_racine_identifie
    ON tickets(cause_racine_identifie);

CREATE TABLE historique_statut (
    id_historique           SERIAL PRIMARY KEY,
    id_ticket               INTEGER NOT NULL REFERENCES tickets(id_ticket),
    id_statut_precedent     INTEGER REFERENCES statuts(id_statut),
    id_statut_suivant       INTEGER NOT NULL REFERENCES statuts(id_statut),
    id_auteur               INTEGER NOT NULL REFERENCES utilisateurs(id_utilisateur),
    date_heure              TIMESTAMPTZ NOT NULL DEFAULT now()
);

CREATE INDEX idx_historique_statut_ticket ON historique_statut(id_ticket);

CREATE TABLE ticket_sla_pause(
    id                      SERIAL PRIMARY KEY,
    id_ticket               INTEGER NOT NULL REFERENCES tickets(id_ticket),
    paused_at               TIMESTAMPTZ,
    resumed_at              TIMESTAMPTZ
);

CREATE INDEX idx_ticket_sla_pause_ticket ON ticket_sla_pause(id_ticket);

-- ============================================================================
-- BLOC 4 : EMAIL SOURCE (métadonnées d'ingestion)
-- ============================================================================

CREATE TABLE emails_sources (
    id_email_source         SERIAL PRIMARY KEY,
    id_ticket               INTEGER NOT NULL REFERENCES tickets(id_ticket),
    message_id_graph        VARCHAR(255) NOT NULL UNIQUE,
    conversation_id_graph   VARCHAR(255) NOT NULL,
    expediteur              VARCHAR(255) NOT NULL,
    objet                   VARCHAR(500),
    corps_email             TEXT,
    date_reception          TIMESTAMPTZ NOT NULL,
    est_email_initial       BOOLEAN NOT NULL DEFAULT FALSE
);

CREATE INDEX idx_email_source_ticket ON emails_sources(id_ticket);
CREATE INDEX idx_email_source_conversation ON emails_sources(conversation_id_graph);

-- Garantit qu'un seul email par ticket est marqué "initial"
CREATE UNIQUE INDEX uq_email_source_initial
    ON emails_sources(id_ticket, est_email_initial)
    WHERE est_email_initial = TRUE;

-- ============================================================================
-- BLOC 5 : COMMENTAIRES & PIÈCES JOINTES
-- ============================================================================

CREATE TABLE pieces_jointes (
    id_piece_jointe     SERIAL PRIMARY KEY,
    id_email_source     INTEGER NOT NULL REFERENCES emails_sources(id_email_source),
    nom_fichier         VARCHAR(255) NOT NULL,
    chemin              VARCHAR(500) NOT NULL,
    taille_octets       BIGINT,
    type_mime           VARCHAR(150)
);

CREATE INDEX idx_piece_jointe_email ON pieces_jointes(id_email_source);

CREATE TABLE commentaires (
    id_commentaire      SERIAL PRIMARY KEY,
    id_ticket           INTEGER NOT NULL REFERENCES tickets(id_ticket),
    id_auteur           INTEGER NOT NULL REFERENCES utilisateurs(id_utilisateur),
    contenu             TEXT NOT NULL,
    date_creation       TIMESTAMPTZ NOT NULL DEFAULT now(),
    est_note_resolution BOOLEAN NOT NULL DEFAULT FALSE,
    -- sanitized_content   TEXT NOT NULL,
    -- Colonne générée pour la recherche plein texte (français)
    contenu_tsv         TSVECTOR GENERATED ALWAYS AS (to_tsvector('french', contenu)) STORED,
    -- embedding_contenu   VECTOR(1536)
);

CREATE INDEX idx_commentaire_ticket ON commentaires(id_ticket);
CREATE INDEX idx_commentaire_note_resolution ON commentaires(est_note_resolution) WHERE est_note_resolution = TRUE;
CREATE INDEX idx_commentaire_contenu_tsv ON commentaires USING GIN(contenu_tsv);
CREATE INDEX idx_commentaire_embedding_contenu
    ON commentaires USING ivfflat (embedding_contenu vector_cosine_ops)
    WITH (lists = 100);

-- ============================================================================
-- BLOC 6 : REJET, RÉASSIGNATION & ESCALADE
-- ============================================================================

CREATE TABLE rejets (
    id_rejet                    SERIAL PRIMARY KEY,
    id_ticket                   INTEGER NOT NULL REFERENCES tickets(id_ticket),
    id_auteur                   INTEGER NOT NULL REFERENCES utilisateurs(id_utilisateur),
    justificatif                TEXT NOT NULL,
    date_proposition            TIMESTAMPTZ NOT NULL DEFAULT now(),
    id_validateur                INTEGER REFERENCES utilisateurs(id_utilisateur),
    decision                     BOOLEAN,
    date_decision                TIMESTAMPTZ,
    CONSTRAINT chk_decision_coherente
        CHECK (
            (decision IS NULL AND id_validateur IS NULL AND date_decision IS NULL)
            OR (decision IS NOT NULL AND id_validateur IS NOT NULL AND date_decision IS NOT NULL)
        )
);

CREATE INDEX idx_rejet_ticket ON rejets(id_ticket);

-- Un seul rejet VALIDÉ (decision = true) par ticket, conformément à la règle métier
CREATE UNIQUE INDEX uq_rejet_valide_par_ticket
    ON rejets(id_ticket)
    WHERE decision = TRUE;

CREATE TABLE entites_externes (
    id_entite_externe   SERIAL PRIMARY KEY,
    nom                 VARCHAR(150) NOT NULL,
    actif               BOOLEAN NOT NULL DEFAULT TRUE
);

CREATE TABLE escalades (
    id_escalade             SERIAL PRIMARY KEY,
    id_ticket               INTEGER NOT NULL REFERENCES tickets(id_ticket),
    id_entite_externe       INTEGER NOT NULL REFERENCES entites_externes(id_entite_externe),
    id_auteur               INTEGER NOT NULL REFERENCES utilisateurs(id_utilisateur),
    date_escalade           TIMESTAMPTZ NOT NULL DEFAULT now(),
    explication             TEXT NOT NULL,
    est_definitif           BOOLEAN NOT NULL DEFAULT FALSE
);

CREATE INDEX idx_escalade_ticket ON escalades(id_ticket);
CREATE INDEX idx_escalade_entite ON escalades(id_entite_externe);

CREATE TABLE reassignations (
    id_reassignation    SERIAL PRIMARY KEY,
    id_ticket           INTEGER NOT NULL REFERENCES tickets(id_ticket),
    id_ancien_assigne   INTEGER REFERENCES utilisateurs(id_utilisateur),
    id_nouvel_assigne   INTEGER NOT NULL REFERENCES utilisateurs(id_utilisateur),
    motif               TEXT NOT NULL,
    id_auteur           INTEGER NOT NULL REFERENCES utilisateurs(id_utilisateur),
    date_reassignation  TIMESTAMPTZ NOT NULL DEFAULT now()
);

CREATE INDEX idx_reassignation_ticket ON reassignations(id_ticket);

-- ============================================================================
-- BLOC 7 : JOURS FÉRIÉS
-- ============================================================================

CREATE TABLE jours_feries (
    id_jour_ferie   SERIAL PRIMARY KEY,
    date            DATE NOT NULL UNIQUE,
    libelle         VARCHAR(150) NOT NULL
);

-- ============================================================================
-- BLOC 8 : NOTIFICATIONS
-- ============================================================================

-- CREATE TABLE types_evenement_notification (
--     id_type_evenement   SERIAL PRIMARY KEY,
--     libelle             VARCHAR(150) NOT NULL UNIQUE
-- );

CREATE TABLE alerte_ticket(
    id                          SERIAL PRIMARY KEY,
    id_ticket                   INTEGER NOT NULL REFERENCES tickets(id_ticket),
    type_alerte                 VARCHAR(150) NOT NULL,
    date_declenchement          TIMESTAMPTZ NOT NULL,
    date_expiration             TIMESTAMPTZ
);

CREATE UNIQUE INDEX idx_alerte_ticket_one_active_ticket
    ON alerte_ticket(id_ticket, type_alerte)
    WHERE date_expiration IS NULL;


CREATE TABLE notifications (
    id_notification         SERIAL PRIMARY KEY,
    id_destinataire         INTEGER NOT NULL REFERENCES utilisateurs(id_utilisateur),
    id_ticket               INTEGER NOT NULL REFERENCES tickets(id_ticket),
    type_evenement          VARCHAR(255) NOT NULL,
    titre                   VARCHAR(255),
    message                 VARCHAR(255),
    date_creation           TIMESTAMPTZ NOT NULL DEFAULT now(),
    est_lue                 BOOLEAN NOT NULL DEFAULT FALSE,
    date_lecture            TIMESTAMPTZ,
    CONSTRAINT chk_date_lecture_coherente
        CHECK (
            (est_lue = FALSE AND date_lecture IS NULL)
            OR (est_lue = TRUE AND date_lecture IS NOT NULL)
        )
);

-- Index composite pour la requête la plus fréquente : notifications non lues d'un utilisateur
CREATE INDEX idx_notification_destinataire_non_lues
    ON notifications(id_destinataire, est_lue)
    WHERE est_lue = FALSE;

CREATE INDEX idx_notification_ticket ON notifications(id_ticket);

-- ============================================================================
-- BLOC 9 : OAuth Token
-- ============================================================================

-- Création du type ENUM PostgreSQL pour les providers
CREATE TYPE oauth_provider AS ENUM (
    'google',
    'microsoft'
);

CREATE TABLE service_account_tokens
(
    id                      SERIAL          NOT NULL,

    email                   VARCHAR(256)    NOT NULL,
    provider                oauth_provider  NOT NULL,

    encrypted_access_token  TEXT            NOT NULL,
    encrypted_refresh_token TEXT                NULL,
    scopes                  TEXT                NULL,
    access_token_expires_at TIMESTAMPTZ         NULL,
    created_at              TIMESTAMPTZ     NOT NULL    DEFAULT NOW(),
    updated_at              TIMESTAMPTZ     NOT NULL    DEFAULT NOW(),

    CONSTRAINT pk_service_account_tokens
        PRIMARY KEY (id),

    CONSTRAINT uq_service_account_tokens_email_provider
        UNIQUE (email, provider)
);

CREATE INDEX idx_service_account_tokens_email
    ON service_account_tokens (email);

CREATE OR REPLACE FUNCTION update_updated_at_column()
RETURNS TRIGGER AS $$
BEGIN
    NEW.updated_at = NOW();
    RETURN NEW;
END;
$$ LANGUAGE plpgsql;

CREATE OR REPLACE TRIGGER tr_service_account_tokens_updated_at
    BEFORE UPDATE ON service_account_tokens
    FOR EACH ROW
    EXECUTE FUNCTION update_updated_at_column();

-- ============================================================================
-- BLOC 10 : Rapport hebdomadaire
-- ============================================================================

CREATE TABLE rapport
(
    id                      SERIAL          PRIMARY KEY,
    date_debut_semaine      TIMESTAMPTZ     NOT NULL,
    type_rapport            VARCHAR(100)    NOT NULL,
    date_envoie             TIMESTAMPTZ     NOT NULL,

    CONSTRAINT uq_rapport_date_debut_semaine_type_rapport
        UNIQUE (date_debut_semaine, type_rapport)
);

-- ============================================================================
-- BLOC 11 : Assistant IA
-- ============================================================================

CREATE TABLE app_documents
(
    id                      SERIAL          PRIMARY KEY,
    -- source_id               VARCHAR(255)    NOT NULL UNIQUE,
    titre                   VARCHAR(255)    NOT NULL,
    contenu                 TEXT            NOT NULL,
    -- type_source             VARCHAR(255)    NOT NULL,
    id_application          INTEGER REFERENCES applications(id_application),
    -- embedding               VECTOR(384),
    nom_fichier             VARCHAR(255) NOT NULL,
    chemin                  VARCHAR(500) NOT NULL
);

-- CREATE INDEX ON app_documents USING ivfflat ("embedding" vector_cosine_ops) WITH (lists = 100);

CREATE TABLE app_document_chunks (
    id SERIAL PRIMARY KEY,
    parent_id INTEGER NOT NULL REFERENCES app_documents(id),
    chunk_index int NOT NULL,
    content text NOT NULL,
    embedding vector(1024) NOT NULL
);

CREATE INDEX ON app_document_chunks USING ivfflat ("embedding" vector_cosine_ops) WITH (lists = 100);


-- ============================================================================
-- DONNÉES DE RÉFÉRENCE INITIALES
-- ============================================================================
INSERT INTO classes_service (code, libelle, duree_sla) VALUES ('CS1', 'CS1', 2) ('CS2', 'CS2', 4) ('CS3', 'CS3', 6) ('CS4', 'CS4', 8);

INSERT INTO roles (libelle) VALUES ('Administrateur'), ('Technicien'), ('Consultant');

-- Mot de passe initial des comptes de démonstration : Sigra@2026
INSERT INTO utilisateurs (identifiant_ad, nom, prenom, email, mot_de_passe_hash, id_role) VALUES
    ('ADMIN01', 'Admin', 'Système', 'admin@entreprise.com', '$pbkdf2-sha512$100000$SdpkH9ZCAX1X4UeUUSsPbg==$o70f3vNRfupdRslAJeEnjrlTf166EJ9XpdEaNdogNNY=', 1),
    ('TECH01', 'Dupont', 'Jean', 'jean.dupont@entreprise.com', '$pbkdf2-sha512$100000$zc+0c0FS/vxT/W72C+dKjw==$dy3BjapRI5JzWTnPSw2Xj0NleP/7WNyV5X1vKstflnM=', 2),
    ('TECH02', 'Martin', 'Marie', 'marie.martin@entreprise.com', '$pbkdf2-sha512$100000$ti8yR4qi3aaz6H82zh4H9A==$n46uwLUvqi75cuVERoNBP4KDVwtNW5nHP0Q5jYD2Ap0=', 2),
    ('CONS01', 'Bernard', 'Pierre', 'pierre.bernard@entreprise.com', '$pbkdf2-sha512$100000$ceDnGIiSTFgaV6Z9cklKFg==$UqyYGSncZE8g6+0Fwlbp53tFy0fSj1Y5gp4tqvHQEfE=', 3);

-- INSERT INTO types_demande (libelle) VALUES ('Réclamation'), ('Demande');

INSERT INTO criticites (libelle, ordre) VALUES ('Majeure', 1), ('Normale', 2), ('Mineure', 3);

INSERT INTO statuts (libelle, est_defaut) VALUES
    ('Nouveau', true), ('En cours', false), ('En attente', false), ('Escaladé', false),
    ('En attente de validation rejet', false), ('Résolu', false), ('Clôturé', false), ('Rejeté', false);

-- Transitions autorisées
INSERT INTO transitions_autorisees (id_statut_origine, id_statut_destination)
SELECT s1.id_statut, s2.id_statut
FROM statuts s1, statuts s2
WHERE (s1.libelle, s2.libelle) IN (
    ('Nouveau', 'En cours'),
    ('Nouveau', 'En attente de validation rejet'),
    ('En cours', 'En attente'),
    ('En cours', 'Escaladé'),
    ('En cours', 'En attente de validation rejet'),
    ('En cours', 'Résolu'),
    ('En attente', 'Escaladé'),
    ('Escaladé', 'Résolu'),
    ('En attente de validation rejet', 'Nouveau'),
    ('En attente de validation rejet', 'Rejeté'),
    ('Résolu', 'Clôturé'),
    ('Résolu', 'En cours'),
    ('Clôturé', 'En cours')
);

INSERT INTO types_evenement_notification (libelle) VALUES
    ('Nouveau ticket créé'),
    ('Ticket en attente depuis plus de 48h'),
    ('Ticket escaladé depuis plus de 48h'),
    ('Ticket à 80% du délai SLA'),
    ('Proposition de rejet soumise'),
    ('Réassignation reçue')
    ('Ticket réouvert');