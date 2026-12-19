# Sécurité

## Signaler une faille

Ne publie pas la faille dans un ticket public. Utilise le signalement privé de GitHub :
https://github.com/ImEr0z/mandarine/security/advisories/new

Ou écris à xteheroz@gmail.com.

Décris ce que tu as trouvé, comment le reproduire et ce que ça permet de faire. Je réponds sous 7 jours.

## Ce qui est couvert

- L'application Mandarine pour Windows (dernière version publiée).
- Le site de présentation (dossier `site/`).

## Comment les téléchargements sont protégés

- Chaque version publie ses empreintes SHA-256 dans `SHA256SUMS.txt`.
- Les actions de la CI sont épinglées à un commit et le jeton du dépôt est en lecture seule par défaut.
- Les tags `v*` sont verrouillés : impossible de les déplacer ou de les supprimer sans droits d'administrateur.
- La signature Authenticode de l'exécutable est prévue. En attendant, Windows peut afficher un avertissement SmartScreen.

## Ce que le site garantit

- Aucun cookie, aucun stockage local, aucun compte, aucun formulaire, aucun traceur.
- Aucune requête vers un service tiers : polices, images et scripts viennent du site lui-même. Le téléchargement se fait sur GitHub, seulement quand on clique.
- Une politique de sécurité de contenu stricte (voir `site/vercel.json`).
