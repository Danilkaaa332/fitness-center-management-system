CREATE TABLE customers (
    id uuid PRIMARY KEY,
    full_name text NOT NULL CHECK (length(btrim(full_name)) > 0),
    phone text NOT NULL CHECK (length(btrim(phone)) > 0),
    birth_date date NOT NULL
);
CREATE TABLE memberships (
    id uuid PRIMARY KEY,
    customer_id uuid NOT NULL REFERENCES customers(id) ON DELETE RESTRICT,
    type text NOT NULL CHECK (length(btrim(type)) > 0),
    start_date date NOT NULL,
    end_date date NOT NULL CHECK (end_date >= start_date),
    price numeric NOT NULL CHECK (price >= 0),
    status text NOT NULL CHECK (status IN ('Active', 'Blocked', 'Frozen')),
    UNIQUE (id, customer_id)
);
CREATE INDEX ix_memberships_customer ON memberships(customer_id);
CREATE TABLE visits (
    id uuid PRIMARY KEY,
    customer_id uuid NOT NULL REFERENCES customers(id) ON DELETE RESTRICT,
    membership_id uuid NOT NULL,
    visit_date timestamp without time zone NOT NULL,
    status text NOT NULL CHECK (status IN ('Registered', 'Cancelled')),
    CONSTRAINT fk_visit_membership_owner FOREIGN KEY (membership_id, customer_id)
        REFERENCES memberships(id, customer_id) ON DELETE RESTRICT
);
CREATE UNIQUE INDEX ux_visits_customer_day ON visits(customer_id, (visit_date::date));
CREATE INDEX ix_visits_membership ON visits(membership_id);
